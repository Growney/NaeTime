using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Pilots;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Online.Client.Sync;

/// <summary>
/// Syncs the sessions this device is timing in NaeTime Online by sending on the integration events its reactions publish about them: the
/// session's details and lanes, its pilots, what changed in each pilot's timing, and its races. NaeTime Online applies each once, in
/// order, and records what changed as its own events.
/// <para>
/// Each link starts with a snapshot of its session as it is now (see <see cref="SyncedEventBatch"/>), then sends each change after it,
/// numbered, from its <see cref="OnlineSyncOutbox"/>. Whenever the device can't be sure it has every change it starts the link again
/// with a new snapshot, which NaeTime Online applies as only what's different: when it starts up, when NaeTime Online says it's out of
/// step, or when a change couldn't be queued.
/// </para>
/// </summary>
public sealed class OnlineSyncService : BackgroundService
{
    private const int BatchSize = 1000;
    // Laps come in bursts as a group of pilots cross the gate; let a burst settle so it goes in one upload.
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);
    // After a failure, the wait before trying again doubles from this, up to the most.
    private static readonly TimeSpan MinimumRetryInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaximumRetryInterval = TimeSpan.FromMinutes(5);
    // The longest the upload loop sleeps, so retries and link checks come round without being woken.
    private static readonly TimeSpan MaximumIdle = TimeSpan.FromMinutes(1);
    // With nothing to send nothing tells the device a link was removed online, so it checks now and then.
    private static readonly TimeSpan LinkCheckInterval = TimeSpan.FromMinutes(5);

    private sealed class LinkState(OnlineSyncOutbox outbox)
    {
        public OnlineSyncOutbox Outbox { get; } = outbox;
        public bool IsSyncing { get; set; }
        public DateTime? LastSyncUtc { get; set; }
        public long Uploads { get; set; }
        public string? Error { get; set; }
        /// <summary>The link no longer exists online, so nothing more is sent until it's checked again.</summary>
        public bool IsRemoved { get; set; }
        public volatile bool CheckNow = true;
        public DateTime NextCheckUtc { get; set; }
        /// <summary>Failures in a row, which set how long to wait before trying again.</summary>
        public int Failures { get; set; }
        public DateTime NextAttemptUtc { get; set; }
    }

    private static readonly Dictionary<Type, PropertyInfo> _sessionIds = SyncedEventTypes.All
        .Select(x => (Type: x, Property: x.GetProperty("SessionId")))
        .Where(x => x.Property?.PropertyType == typeof(Guid))
        .ToDictionary(x => x.Type, x => x.Property!);
    private static readonly HashSet<Type> _syncedTypes = [.. SyncedEventTypes.All];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OnlineSessionLinkProjection _links;
    private readonly OnlineApiClient _api;
    private readonly OnlineAuthenticationService _authentication;
    private readonly IEventChannel _eventChannel;
    private readonly ILogger<OnlineSyncService> _logger;
    private readonly OnlinePilotLinker _pilotLinker;
    private readonly string _legacyOutboxDirectory;

    // By client session id.
    private readonly ConcurrentDictionary<Guid, LinkState> _states = new();
    private readonly SemaphoreSlim _wake = new(0);

    public OnlineSyncService(IServiceScopeFactory scopeFactory, OnlineSessionLinkProjection links, OnlineApiClient api, OnlineAuthenticationService authentication,
        IEventChannel eventChannel, IHostEnvironment environment, ILogger<OnlineSyncService> logger, OnlinePilotLinker pilotLinker)
    {
        _pilotLinker = pilotLinker;
        _scopeFactory = scopeFactory;
        _links = links;
        _api = api;
        _authentication = authentication;
        _eventChannel = eventChannel;
        _logger = logger;
        _legacyOutboxDirectory = Path.Combine(environment.ContentRootPath, "naetime-online-sync");
    }

    /// <summary>Asks for waiting events to be sent now, rather than at the next retry, and the link checked.</summary>
    public void RequestSync(Guid? sessionId = null)
    {
        foreach (LinkState state in sessionId is Guid id ? _states.TryGetValue(id, out LinkState? one) ? [one] : [] : _states.Values)
        {
            state.CheckNow = true;
        }
        Wake();
    }

    public OnlineSyncStatus GetStatus(Guid sessionId)
    {
        if (!_states.TryGetValue(sessionId, out LinkState? state))
        {
            return new OnlineSyncStatus(false, null, 0, _authentication.IsConnected ? null : "Sign in to NaeTime Online to sync.");
        }
        return new OnlineSyncStatus(state.IsSyncing, state.LastSyncUtc, state.Uploads, state.Error);
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DeleteLegacyOutbox();
        _authentication.Changed += OnAuthenticationChanged;
        _links.Changed += OnLinkChanged;
        try
        {
            // Subscribed before any link is started, so every event published after its snapshot is taken is seen.
            Task forwarding = Forward(stoppingToken);
            Wake();
            await UploadLoop(stoppingToken).ConfigureAwait(false);
            await forwarding.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _authentication.Changed -= OnAuthenticationChanged;
            _links.Changed -= OnLinkChanged;
        }
    }

    // Signing in again is worth trying straight away, whatever failed before.
    private void OnAuthenticationChanged() => RequestSync();

    private void OnLinkChanged(Guid sessionId) => Wake();

    /// <summary>Earlier versions kept each link's events on disk; they're sent in a snapshot now instead.</summary>
    private void DeleteLegacyOutbox()
    {
        try
        {
            if (Directory.Exists(_legacyOutboxDirectory))
            {
                Directory.Delete(_legacyOutboxDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Couldn't delete the old NaeTime Online sync folder {Directory}", _legacyOutboxDirectory);
        }
    }

    /// <summary>The link's state, with a new outbox the first time, or when the session has been linked again.</summary>
    private LinkState GetState(OnlineSessionLink link)
        => _states.AddOrUpdate(link.SessionId,
            _ => new LinkState(new OnlineSyncOutbox(link.LinkId)),
            (_, existing) => existing.Outbox.LinkId == link.LinkId ? existing : new LinkState(new OnlineSyncOutbox(link.LinkId)));

    /// <summary>Puts every synced integration event about a linked session in its outbox, in the order they're published.</summary>
    private async Task Forward(CancellationToken cancellationToken)
    {
        await foreach (object @event in _eventChannel.SubscribeAsync(typeof(object), cancellationToken).ConfigureAwait(false))
        {
            if (!_syncedTypes.Contains(@event.GetType()))
            {
                continue;
            }
            if (_sessionIds.TryGetValue(@event.GetType(), out PropertyInfo? sessionIdProperty))
            {
                if (_links.GetLink((Guid)sessionIdProperty.GetValue(@event)!) is not OnlineSessionLink link)
                {
                    continue;
                }
                Queue(link, @event);
            }
            else
            {
                // About a pilot or a track rather than a session: every linked session may show them.
                foreach (OnlineSessionLink link in _links.GetLinks())
                {
                    Queue(link, @event);
                }
            }
            Wake();
        }
    }

    private void Queue(OnlineSessionLink link, object @event)
    {
        OnlineSyncOutbox outbox = GetState(link).Outbox;
        try
        {
            outbox.Add(@event);
            // A pilot new to the session needs their details too. They're looked up when uploading, so a query doesn't hold up events.
            if (@event is SessionPilotAttended attended)
            {
                outbox.NeedPilotDetails(attended.PilotId);
            }
            // As does the track the session is on, which may be a new one.
            if (@event is SessionDetailsChanged details)
            {
                outbox.NeedTrackDetails(details.TrackId);
            }
        }
        catch (Exception ex)
        {
            // Without it NaeTime Online would never have the change, so the link starts again with a snapshot that does.
            _logger.LogWarning(ex, "Couldn't queue a {EventType} event for NaeTime Online, so session {SessionId} is being started again", @event.GetType().Name, link.SessionId);
            outbox.RequireStart();
        }
    }

    private async Task UploadLoop(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _wake.WaitAsync(GetIdle(), stoppingToken).ConfigureAwait(false);
            await Task.Delay(Debounce, stoppingToken).ConfigureAwait(false);

            IReadOnlyList<OnlineSessionLink> links = _links.GetLinks();
            foreach (Guid unlinked in _states.Keys.Where(x => links.All(link => link.SessionId != x)).ToList())
            {
                _states.TryRemove(unlinked, out _);
            }
            if (!_authentication.IsConnected)
            {
                continue;
            }
            foreach (OnlineSessionLink link in links)
            {
                await SyncLink(link, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>How long to sleep unless woken: until the next retry that's due, up to <see cref="MaximumIdle"/>.</summary>
    private TimeSpan GetIdle()
    {
        DateTime now = DateTime.UtcNow;
        TimeSpan idle = MaximumIdle;
        foreach (LinkState state in _states.Values.Where(x => x.Failures > 0 && !x.IsRemoved))
        {
            TimeSpan untilRetry = state.NextAttemptUtc - now;
            if (untilRetry < idle)
            {
                idle = untilRetry;
            }
        }
        return idle < TimeSpan.Zero ? TimeSpan.Zero : idle;
    }

    private async Task SyncLink(OnlineSessionLink link, CancellationToken cancellationToken)
    {
        LinkState state = GetState(link);
        OnlineSyncOutbox outbox = state.Outbox;
        DateTime now = DateTime.UtcNow;
        bool checkNow = state.CheckNow;
        bool waiting = outbox.HasWaiting;
        if (state.IsRemoved && !checkNow)
        {
            return;
        }
        if (!checkNow && (waiting ? now < state.NextAttemptUtc : now < state.NextCheckUtc))
        {
            return;
        }
        state.CheckNow = false;
        state.NextCheckUtc = now + LinkCheckInterval;

        state.IsSyncing = true;
        SyncedEventBatch? sending = null;
        try
        {
            if (!waiting)
            {
                _ = await _api.GetSyncState(link.LinkId, cancellationToken).ConfigureAwait(false) ?? throw new OnlineLinkRemovedException();
                Succeeded(state);
                return;
            }

            if (outbox.NeedsStart && !await Start(link, outbox).ConfigureAwait(false))
            {
                state.CheckNow = true;
                Wake();
                return;
            }
            await AddDetails(outbox).ConfigureAwait(false);

            while ((sending = outbox.Peek(BatchSize)) != null)
            {
                await _api.PostEvents(link.LinkId, sending, cancellationToken).ConfigureAwait(false);
                outbox.Sent(sending);
                state.Uploads += sending.Events.Count;
            }

            state.LastSyncUtc = DateTime.UtcNow;
            Succeeded(state);
        }
        catch (OnlineSyncOutOfStepException ex)
        {
            _logger.LogWarning("NaeTime Online is out of step with session {SessionId}, so it's being started again: {Message}", link.SessionId, ex.Message);
            outbox.RequireStart();
            state.Error = null;
            // Straight away the first time; if it keeps happening, backing off.
            Failed(state);
            Wake();
        }
        catch (OnlineLinkRemovedException ex)
        {
            // Kept, in case it's only gone for now; nothing more is sent until it's checked again.
            state.IsRemoved = true;
            state.Error = ex.Message;
        }
        catch (OnlineNotConnectedException ex)
        {
            // Tried again once signed in.
            state.Error = ex.Message;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest && sending is { IsSnapshot: false })
        {
            // NaeTime Online won't take these changes, and won't be sent anything after them until it does. A snapshot may say the same
            // thing in a way it will take.
            _logger.LogWarning(ex, "NaeTime Online refused changes to session {SessionId}, so it's being started again", link.SessionId);
            outbox.RequireStart();
            state.Error = ex.Message;
            Failed(state);
            Wake();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Syncing session {SessionId} to NaeTime Online failed", link.SessionId);
            state.Error = ex is HttpRequestException ? $"Couldn't reach NaeTime Online: {ex.Message}" : ex.Message;
            Failed(state);
        }
        finally
        {
            state.IsSyncing = false;
        }
    }

    private static void Succeeded(LinkState state)
    {
        state.Error = null;
        state.IsRemoved = false;
        state.Failures = 0;
        state.NextAttemptUtc = DateTime.MinValue;
    }

    /// <summary>Waits longer before trying again after each failure in a row: not at all the first time, then doubling, with some jitter.</summary>
    private static void Failed(LinkState state)
    {
        TimeSpan wait = state.Failures == 0
            ? TimeSpan.Zero
            : TimeSpan.FromTicks(Math.Min(MaximumRetryInterval.Ticks, MinimumRetryInterval.Ticks << Math.Min(state.Failures - 1, 16)));
        state.Failures++;
        state.NextAttemptUtc = DateTime.UtcNow + wait * (0.8 + Random.Shared.NextDouble() * 0.4);
    }

    /// <summary>Starts the link again with a snapshot of its session, holding the changes published while it's taken to go after it.</summary>
    /// <returns>False when the link was told to start again while the snapshot was taken, so it needs another.</returns>
    private async Task<bool> Start(OnlineSessionLink link, OnlineSyncOutbox outbox)
    {
        outbox.BeginStart();
        List<object> snapshot;
        try
        {
            snapshot = await GetStartEvents(link.SessionId).ConfigureAwait(false);
        }
        catch
        {
            outbox.AbandonStart();
            throw;
        }
        if (!outbox.CompleteStart(snapshot))
        {
            return false;
        }
        _logger.LogInformation("Starting session {SessionId} in NaeTime Online with a snapshot of {Count} events", link.SessionId, snapshot.Count);
        return true;
    }

    /// <summary>Adds the details of pilots who've joined the session, and of the track it's on, since it was last uploaded.</summary>
    private async Task AddDetails(OnlineSyncOutbox outbox)
    {
        IReadOnlyList<Guid> pilots = outbox.TakePilotsNeedingDetails();
        IReadOnlyList<Guid> tracks = outbox.TakeTracksNeedingDetails();
        if (pilots.Count == 0 && tracks.Count == 0)
        {
            return;
        }
        try
        {
            if (pilots.Count > 0)
            {
                foreach (PilotDetailsChanged details in await GetPilotDetails(pilots).ConfigureAwait(false))
                {
                    outbox.Add(details);
                }
            }
            foreach (Guid trackId in tracks)
            {
                if (await GetTrackDetails(trackId).ConfigureAwait(false) is TrackDetailsChanged details)
                {
                    outbox.Add(details);
                }
            }
        }
        catch
        {
            // They'd be missing online, so the link starts again with a snapshot that has them.
            outbox.RequireStart();
            throw;
        }
    }

    /// <summary>
    /// The integration events that describe the session as it is now, as if each part of it had just been recorded: its details,
    /// lanes and pilots, every pilot's timing, and its races.
    /// </summary>
    private async Task<List<object>> GetStartEvents(Guid sessionId)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        ITimingQueryHandler timing = scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>();
        OpenPracticeSession session = await timing.GetByIdAsync(sessionId).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The session no longer exists on this device.");
        const SessionType type = SessionType.OpenPractice;

        List<object> events =
        [
            new SessionDetailsChanged(session.Id, type, session.Name, session.TrackId, session.MinimumLapTime, session.MaximumLapTime),
            session.IsActive ? new SessionActivated(session.Id, type) : new SessionDeactivated(session.Id, type),
            .. session.Lanes.Select(x => new SessionLaneChanged(session.Id, type, x.Lane, x.PilotId, x.IsEnabled, x.BandId, x.FrequencyInMHz)),
            .. session.AttendingPilots.Select(x => new SessionPilotAttended(session.Id, type, x)),
        ];

        SessionTimingInformation sessionTiming = await timing.GetTimingInformation(session.Id, session.TrackId).ConfigureAwait(false);
        IReadOnlyList<OpenPracticeRace> races = await timing.GetSessionRaces(session.Id).ConfigureAwait(false);

        HashSet<Guid> pilots = [.. session.AttendingPilots, .. sessionTiming.PilotDetections.Keys, .. races.SelectMany(x => x.Pilots).Select(x => x.PilotId)];
        events.AddRange(await GetPilotDetails(pilots).ConfigureAwait(false));

        foreach (Guid pilotId in sessionTiming.PilotDetections.Keys)
        {
            SessionPilotTimingInfo pilotTiming = await timing.GetTimingInformation(session.Id, session.TrackId, pilotId).ConfigureAwait(false);
            events.AddRange(PilotTimingChanges.Between(session.Id, type, session.TrackId, pilotId, null, pilotTiming));
            if (pilotTiming.GetLastLapGateDetection() is Detection last)
            {
                events.Add(new PilotsMostRecentDetectionChanged(session.Id, type, session.TrackId, last.Id, pilotId, last.UtcTime));
            }
        }

        events.AddRange(races.Select(x => new RaceChanged(session.Id, type, x)));
        if (await GetTrackDetails(session.TrackId).ConfigureAwait(false) is TrackDetailsChanged track)
        {
            events.Add(track);
        }
        return events;
    }

    /// <summary>The track's details as they are now; null when it no longer exists on this device.</summary>
    private async Task<TrackDetailsChanged?> GetTrackDetails(Guid trackId)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        ITrackQueryHandler tracks = scope.ServiceProvider.GetRequiredService<ITrackQueryHandler>();
        return await tracks.GetTrack(trackId).ConfigureAwait(false) is Track track ? new TrackDetailsChanged(track.Id, track.Name) : null;
    }

    private async Task<IReadOnlyList<PilotDetailsChanged>> GetPilotDetails(IReadOnlyCollection<Guid> pilotIds)
    {
        // Matched to their NaeTime Online pilots first, by email, so their ids go with them (matching later syncs them again).
        await _pilotLinker.Link(pilotIds).ConfigureAwait(false);
        using IServiceScope scope = _scopeFactory.CreateScope();
        IPilotQueryHandler pilots = scope.ServiceProvider.GetRequiredService<IPilotQueryHandler>();
        return (await pilots.GetAllPilots().ConfigureAwait(false))
            .Where(x => pilotIds.Contains(x.Id))
            // What's shown of the pilot, and the NaeTime Online pilot they're matched to; never their email or binding phrase.
            .Select(x => new PilotDetailsChanged(x.Id, x.Firstname, x.Lastname, x.Callsign, x.Colour, x.OnlinePilotId))
            .ToList();
    }
}
