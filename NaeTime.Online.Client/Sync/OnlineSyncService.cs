using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;
using System.Reflection;
using SessionType = NaeTime.Events.Integration.Models.SessionType;

namespace NaeTime.Online.Client.Sync;

/// <summary>
/// Syncs linked sessions to NaeTime Online by sending on the integration events the device's reactions publish about them: the
/// session's details and lanes, its pilots, what changed in each pilot's timing, and its races. NaeTime Online applies them in order
/// and records what changed as its own events.
/// <para>
/// Each link's events wait in an <see cref="OnlineSyncOutbox"/> on disk until NaeTime Online has them, so nothing is lost while the
/// device is offline. A link is started with the events that describe its session as it is now (as if each part had just been
/// recorded), which is also how it recovers if events go missing: NaeTime Online says it's out of step and the link is started again.
/// </para>
/// </summary>
public sealed class OnlineSyncService : BackgroundService
{
    private const int BatchSize = 1000;
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);
    // Laps come in bursts as a group of pilots cross the gate; let a burst settle so it goes in one upload.
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);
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
    private readonly string _outboxDirectory;

    // By client session id.
    private readonly ConcurrentDictionary<Guid, LinkState> _states = new();
    private readonly SemaphoreSlim _wake = new(0);

    public OnlineSyncService(IServiceScopeFactory scopeFactory, OnlineSessionLinkProjection links, OnlineApiClient api, OnlineAuthenticationService authentication,
        IEventChannel eventChannel, IHostEnvironment environment, ILogger<OnlineSyncService> logger)
    {
        _scopeFactory = scopeFactory;
        _links = links;
        _api = api;
        _authentication = authentication;
        _eventChannel = eventChannel;
        _logger = logger;
        _outboxDirectory = Path.Combine(environment.ContentRootPath, "naetime-online-sync");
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
        _authentication.Changed += Wake;
        _links.Changed += OnLinkChanged;
        try
        {
            // Subscribed first, so no event published from now on is missed.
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
            _authentication.Changed -= Wake;
            _links.Changed -= OnLinkChanged;
        }
    }

    private void OnLinkChanged(Guid sessionId) => Wake();

    /// <summary>The link's state, opening its outbox the first time, or a new one when the session has been linked again.</summary>
    private LinkState GetState(OnlineSessionLink link)
        => _states.AddOrUpdate(link.SessionId,
            _ => new LinkState(OnlineSyncOutbox.Open(_outboxDirectory, link.LinkId)),
            (_, existing) =>
            {
                if (existing.Outbox.LinkId == link.LinkId)
                {
                    return existing;
                }
                existing.Outbox.Delete();
                return new LinkState(OnlineSyncOutbox.Open(_outboxDirectory, link.LinkId));
            });

    /// <summary>Puts every synced integration event about a linked session in its outbox, in the order they're published.</summary>
    private async Task Forward(CancellationToken cancellationToken)
    {
        await foreach (object @event in _eventChannel.SubscribeAsync(typeof(object), cancellationToken).ConfigureAwait(false))
        {
            if (!_syncedTypes.Contains(@event.GetType()))
            {
                continue;
            }
            try
            {
                if (_sessionIds.TryGetValue(@event.GetType(), out PropertyInfo? sessionIdProperty))
                {
                    if (_links.GetLink((Guid)sessionIdProperty.GetValue(@event)!) is not OnlineSessionLink link)
                    {
                        continue;
                    }
                    OnlineSyncOutbox outbox = GetState(link).Outbox;
                    outbox.Add(@event);
                    // A pilot new to the session needs their details too.
                    if (@event is SessionPilotAttended attended)
                    {
                        foreach (PilotDetailsChanged details in await GetPilotDetails([attended.PilotId]).ConfigureAwait(false))
                        {
                            outbox.Add(details);
                        }
                    }
                }
                else
                {
                    // About a pilot rather than a session: every linked session may show them.
                    foreach (OnlineSessionLink link in _links.GetLinks())
                    {
                        GetState(link).Outbox.Add(@event);
                    }
                }
                Wake();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Couldn't queue a {EventType} event for NaeTime Online", @event.GetType().Name);
            }
        }
    }

    private async Task UploadLoop(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _wake.WaitAsync(RetryInterval, stoppingToken).ConfigureAwait(false);
            await Task.Delay(Debounce, stoppingToken).ConfigureAwait(false);

            IReadOnlyList<OnlineSessionLink> links = _links.GetLinks();
            foreach (Guid unlinked in _states.Keys.Where(x => links.All(link => link.SessionId != x)).ToList())
            {
                if (_states.TryRemove(unlinked, out LinkState? removed))
                {
                    removed.Outbox.Delete();
                }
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

    private async Task SyncLink(OnlineSessionLink link, CancellationToken cancellationToken)
    {
        LinkState state = GetState(link);
        OnlineSyncOutbox outbox = state.Outbox;
        bool check = state.CheckNow || DateTime.UtcNow >= state.NextCheckUtc;
        bool waiting = outbox.NeedsStart || outbox.Count > 0;
        if ((state.IsRemoved && !state.CheckNow) || (!waiting && !check))
        {
            return;
        }
        state.CheckNow = false;
        state.NextCheckUtc = DateTime.UtcNow + LinkCheckInterval;

        state.IsSyncing = true;
        try
        {
            if (!waiting)
            {
                _ = await _api.GetSyncState(link.LinkId, cancellationToken).ConfigureAwait(false) ?? throw new OnlineLinkRemovedException();
                state.IsRemoved = false;
                state.Error = null;
                return;
            }

            if (outbox.NeedsStart)
            {
                outbox.Start(await GetStartEvents(link.SessionId).ConfigureAwait(false));
                _logger.LogInformation("Starting session {SessionId} in NaeTime Online with {Count} events", link.SessionId, outbox.Count);
            }

            while (true)
            {
                (IReadOnlyList<SyncedEvent> events, bool isStart) = outbox.Peek(BatchSize);
                if (events.Count == 0)
                {
                    break;
                }
                await _api.PostEvents(link.LinkId, new SyncedEventBatch(isStart, events), cancellationToken).ConfigureAwait(false);
                outbox.Sent(events.Count);
                state.Uploads += events.Count;
            }

            state.LastSyncUtc = DateTime.UtcNow;
            state.Error = null;
            state.IsRemoved = false;
        }
        catch (OnlineSyncOutOfStepException ex)
        {
            _logger.LogWarning("NaeTime Online is out of step with session {SessionId}, so it's being started again: {Message}", link.SessionId, ex.Message);
            outbox.RequireStart();
            state.Error = null;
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
            state.Error = ex.Message;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Syncing session {SessionId} to NaeTime Online failed", link.SessionId);
            state.Error = ex is HttpRequestException ? $"Couldn't reach NaeTime Online: {ex.Message}" : ex.Message;
        }
        finally
        {
            state.IsSyncing = false;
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
        return events;
    }

    private async Task<IReadOnlyList<PilotDetailsChanged>> GetPilotDetails(IReadOnlyCollection<Guid> pilotIds)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IPilotQueryHandler pilots = scope.ServiceProvider.GetRequiredService<IPilotQueryHandler>();
        return (await pilots.GetAllPilots().ConfigureAwait(false))
            .Where(x => pilotIds.Contains(x.Id))
            // What's shown of the pilot; never their binding phrase.
            .Select(x => new PilotDetailsChanged(x.Id, x.Firstname, x.Lastname, x.Callsign, x.Colour))
            .ToList();
    }
}
