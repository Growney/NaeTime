using Microsoft.Extensions.DependencyInjection;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

/// <summary>The kinds of timing data the <see cref="TimingService"/> holds for a session.</summary>
[Flags]
public enum TimingData
{
    None = 0,
    /// <summary>Pilots' timing: detections, moments, laps and records (and with them the session's timing).</summary>
    PilotTiming = 1,
    /// <summary>Pilots' most recent lap gate detection.</summary>
    LastDetection = 2,
    /// <summary>The session's races.</summary>
    Races = 4,
    /// <summary>Pilots' own lap time limits.</summary>
    LapTimeOverrides = 8,
    All = PilotTiming | LastDetection | Races | LapTimeOverrides,
}

/// <summary>
/// Some of a session's timing data changed in the <see cref="TimingService"/>.
/// </summary>
/// <param name="PilotId">The pilot whose data changed, or null when it may have changed for any pilot in the session.</param>
public record TimingChange(Guid SessionId, Guid? PilotId, TimingData Data)
{
    /// <summary>
    /// Whether the change is to any of <paramref name="data"/> in the session, for the pilot (or for any pilot when
    /// <paramref name="pilotId"/> is null).
    /// </summary>
    public bool Affects(Guid sessionId, TimingData data, Guid? pilotId = null)
        => SessionId == sessionId && (Data & data) != TimingData.None && (PilotId == null || pilotId == null || PilotId == pilotId);
}

/// <summary>A pilot's most recent lap gate detection.</summary>
public record PilotLastDetection(Guid DetectionId, DateTime UtcTime);

/// <summary>
/// The client's single source of timing data. The UI never queries the server for timing itself: it reads the current state
/// from here when it's created, then listens to <see cref="Changed"/> and reads the state again when something it shows changed.
/// <para>
/// When created, the service loads the active session's timing, then keeps it up to date from the server's integration events,
/// loading only what changed. Any other session is loaded the first time something asks for it and kept up to date from then
/// on. Until a session has loaded its getters return null; <see cref="Changed"/> is raised for the whole session once it has.
/// </para>
/// <para>
/// <see cref="Changed"/> may be raised outside a component's render context, so handlers should use <c>InvokeAsync</c>.
/// </para>
/// </summary>
public sealed class TimingService : IAsyncDisposable
{
    private static readonly SessionPilotTimingInfo NoTiming = new([], new Dictionary<Guid, Detection>(), [], new Dictionary<uint, OpenPracticeLapRecord>());
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);
    // The shortest gap between one round of loads and the next. A busy track (or a timer seeing false passes) sends timing changes
    // several times a second; each round's loads are decoded on the browser's one thread, so without a gap the browser can spend
    // most of its time loading. Changes in the gap are queued and loaded together. Last detections are shown straight away from
    // their events, so lap gate passes don't wait for this.
    private static readonly TimeSpan MinimumLoadInterval = TimeSpan.FromMilliseconds(750);
    // Up to this many pilots changed at once are loaded one by one; more load the whole session. A pilot's timing is only their
    // own detections and laps, so a few of them are far less to fetch and decode than everyone's.
    private const int MaximumPilotLoads = 4;

    private sealed class SessionState(Guid sessionId)
    {
        public Guid SessionId { get; } = sessionId;
        // Null until the session has been found; stays null if it doesn't exist (it then has no timing).
        public Guid? TrackId { get; set; }
        public volatile bool IsLoaded;
        public volatile bool IsLoading;
        // A pilot's lap limits changed while the session was loading, so what was loaded may be out of date.
        public volatile bool LapTimeOverridesChangedWhileLoading;

        public ConcurrentDictionary<Guid, SessionPilotTimingInfo> PilotTiming { get; } = new();
        // The session's timing put together from PilotTiming; null when it needs putting together again.
        public SessionTimingInformation? Timing { get; set; }
        // Null values are pilots known to have no lap gate detection.
        public ConcurrentDictionary<Guid, PilotLastDetection?> LastDetections { get; } = new();
        public IReadOnlyList<OpenPracticeRace> Races { get; set; } = [];
        // The track the session is timed on; its detectors are the lap gate then the splits.
        public Track? Track { get; set; }
        public ConcurrentDictionary<Guid, PilotLapTimeOverrides> LapTimeOverrides { get; } = new();
    }

    private readonly IEventChannel _eventChannel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IntegrationEventClient _integrationEventClient;
    private readonly CancellationTokenSource _cts = new();

    // Every session being kept up to date.
    private readonly ConcurrentDictionary<Guid, SessionState> _sessions = new();

    // Work waiting for the load loop. All loading happens there, one load at a time, so a load started after a change is always
    // the one left in the cache. Bursts of events are coalesced: whatever queues up while a load runs is loaded together.
    private readonly ConcurrentDictionary<Guid, byte> _sessionsToLoad = new();
    private readonly ConcurrentDictionary<(Guid SessionId, Guid PilotId), byte> _pilotTimingToLoad = new();
    private readonly ConcurrentDictionary<Guid, byte> _racesToLoad = new();
    private readonly ConcurrentDictionary<Guid, byte> _lapTimeOverridesToLoad = new();
    private readonly SemaphoreSlim _loadSignal = new(0, 1);

    /// <summary>Some timing data changed. Read the current state again if the change <see cref="TimingChange.Affects"/> what's shown.</summary>
    public event Action<TimingChange>? Changed;

    /// <summary>
    /// The server's clock minus this browser's, as of the last time races were loaded. Race countdowns and time outs are judged
    /// by the server's clock.
    /// </summary>
    public TimeSpan ServerClockOffset { get; private set; }

    /// <summary>The server's clock now, going by <see cref="ServerClockOffset"/>.</summary>
    public DateTime ServerUtcNow => DateTime.UtcNow + ServerClockOffset;

    public TimingService(IEventChannel eventChannel, IServiceScopeFactory scopeFactory, IntegrationEventClient integrationEventClient)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _integrationEventClient = integrationEventClient ?? throw new ArgumentNullException(nameof(integrationEventClient));

        // Events published while the connection was down were missed, so everything held may be out of date.
        _integrationEventClient.Connection.Reconnected += OnReconnected;

        _ = ListenForIntegrationEventsAsync(_cts.Token);
        _ = ProcessLoadsAsync(_cts.Token);
        _ = LoadActiveSessionAsync(_cts.Token);
    }

    #region Current state

    /// <summary>True once the session's timing has loaded.</summary>
    public bool IsSessionLoaded(Guid sessionId) => GetSession(sessionId).IsLoaded;

    /// <summary>
    /// The track the session is timed on; null until the session has loaded (or if the track can't be found). Its detectors are
    /// the lap gate then the splits, so a track with more than one is timed in splits.
    /// </summary>
    public Track? GetSessionTrack(Guid sessionId)
    {
        SessionState session = GetSession(sessionId);
        return session.IsLoaded ? session.Track : null;
    }

    /// <summary>The timing of every pilot with detections in the session; null until the session has loaded.</summary>
    public SessionTimingInformation? GetSessionTiming(Guid sessionId)
    {
        SessionState session = GetSession(sessionId);
        if (!session.IsLoaded)
        {
            return null;
        }
        return session.Timing ??= BuildSessionTiming(session);
    }

    /// <summary>
    /// The pilots with timing in the session; null until the session has loaded. With <see cref="GetPilotTiming"/>, a cheaper way
    /// to read pilots' detections than <see cref="GetSessionTiming"/>, which puts the whole session's timing together again after
    /// any pilot's changes.
    /// </summary>
    public IReadOnlyCollection<Guid>? GetSessionPilotIds(Guid sessionId)
    {
        SessionState session = GetSession(sessionId);
        return session.IsLoaded ? session.PilotTiming.Keys.ToList() : null;
    }

    /// <summary>The pilot's timing in the session; null until the session has loaded.</summary>
    public SessionPilotTimingInfo? GetPilotTiming(Guid sessionId, Guid pilotId)
    {
        SessionState session = GetSession(sessionId);
        if (!session.IsLoaded)
        {
            return null;
        }
        return session.PilotTiming.TryGetValue(pilotId, out SessionPilotTimingInfo? timing) ? timing : NoTiming;
    }

    /// <summary>
    /// The pilot's most recent lap gate detection in the session; null when they have none or the session hasn't loaded yet.
    /// </summary>
    public PilotLastDetection? GetPilotLastDetection(Guid sessionId, Guid pilotId)
    {
        SessionState session = GetSession(sessionId);
        return session.IsLoaded && session.LastDetections.TryGetValue(pilotId, out PilotLastDetection? lastDetection) ? lastDetection : null;
    }

    /// <summary>Every race set up in the session, whatever its status, in the order they started; null until the session has loaded.</summary>
    public IReadOnlyList<OpenPracticeRace>? GetSessionRaces(Guid sessionId)
    {
        SessionState session = GetSession(sessionId);
        return session.IsLoaded ? session.Races : null;
    }

    /// <summary>The race most recently started in the session, whatever its status; null when there's none or the session hasn't loaded yet.</summary>
    public OpenPracticeRace? GetLatestRace(Guid sessionId)
    {
        IReadOnlyList<OpenPracticeRace>? races = GetSessionRaces(sessionId);
        return races is { Count: > 0 } ? races[^1] : null;
    }

    /// <summary>
    /// The pilot's own lap time limits in the session, which replace the session's (null where they use the session's); null
    /// until the session has loaded.
    /// </summary>
    public PilotLapTimeOverrides? GetPilotLapTimeOverrides(Guid sessionId, Guid pilotId)
    {
        SessionState session = GetSession(sessionId);
        if (!session.IsLoaded)
        {
            return null;
        }
        return session.LapTimeOverrides.TryGetValue(pilotId, out PilotLapTimeOverrides? overrides) ? overrides : new PilotLapTimeOverrides(pilotId, null, null);
    }

    /// <summary>The session's state, starting to load and keep it up to date if this is the first time it's been asked for.</summary>
    private SessionState GetSession(Guid sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out SessionState? session))
        {
            return session;
        }

        session = _sessions.GetOrAdd(sessionId, id => new SessionState(id));
        if (_sessionsToLoad.TryAdd(sessionId, 0))
        {
            SignalLoad();
        }
        return session;
    }

    /// <summary>Puts the session's timing together from its pilots' timing, the same way the server does.</summary>
    private static SessionTimingInformation BuildSessionTiming(SessionState session) => LapTimingCalculations.CombinePilotTiming(session.PilotTiming);

    #endregion

    #region Reacting to changes

    private async Task ListenForIntegrationEventsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (object @event in _eventChannel.SubscribeAsync<object>(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    Handle(@event);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"TimingService failed to handle {@event.GetType().Name}: {ex}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Handle(object @event)
    {
        switch (@event)
        {
            case SessionActivated activated when activated.SessionType == NaeTime.Events.Integration.Models.SessionType.OpenPractice:
                // Start keeping the new active session up to date.
                GetSession(activated.SessionId);
                break;
            case PilotsTimingChanged changed:
                if (TryGetTrackedSession(changed.SessionId, changed.TrackId, out SessionState? timingSession))
                {
                    _pilotTimingToLoad[(changed.SessionId, changed.PilotId)] = 0;
                    // Marshalling a race pilot's detections (or ending their pack) changes the race.
                    if (IsInRace(timingSession, changed.PilotId))
                    {
                        _racesToLoad[changed.SessionId] = 0;
                    }
                    SignalLoad();
                }
                break;
            case PilotsMostRecentDetectionChanged changed:
                // The event carries the detection, so it's shown straight away rather than once the pilot's timing has reloaded.
                SetLastDetection(changed.SessionId, changed.TrackId, changed.PilotId, new PilotLastDetection(changed.DetectionId, changed.UtcTime));
                break;
            case PilotsMostRecentDetectionCleared cleared:
                SetLastDetection(cleared.SessionId, cleared.TrackId, cleared.PilotId, null);
                break;
            case PilotMinimumLapTimeChanged changed:
                SetLapTimeOverride(changed.SessionId, changed.PilotId, x => x with { MinimumLapTime = changed.MinimumLapTime });
                break;
            case PilotMaximumLapTimeChanged changed:
                SetLapTimeOverride(changed.SessionId, changed.PilotId, x => x with { MaximumLapTime = changed.MaximumLapTime });
                break;
            case RaceCountdownStarted x: QueueRaces(x.SessionId); break;
            case RaceStarted x: QueueRaces(x.SessionId); break;
            case RaceHoleshot x: QueueRaces(x.SessionId); break;
            case RaceLapCompleted x: QueueRaces(x.SessionId); break;
            case RaceDetectionValidityChanged x: QueueRaces(x.SessionId); break;
            case RacePilotDown x: QueueRaces(x.SessionId); break;
            case RacePilotRecovered x: QueueRaces(x.SessionId); break;
            case RaceAllPilotsDone x: QueueRaces(x.SessionId); break;
            case RaceFinished x: QueueRaces(x.SessionId); break;
            case RaceCancelled x: QueueRaces(x.SessionId); break;
        }
    }

    /// <summary>
    /// The session, if it's being kept up to date (and the change is on its track). Changes while it's still loading are queued
    /// too, as the load may have read the server before them.
    /// </summary>
    private bool TryGetTrackedSession(Guid sessionId, Guid? trackId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SessionState? session)
    {
        if (!_sessions.TryGetValue(sessionId, out session) || !(session.IsLoaded || session.IsLoading))
        {
            session = null;
            return false;
        }
        if (trackId.HasValue && session.TrackId.HasValue && session.TrackId != trackId)
        {
            session = null;
            return false;
        }
        return true;
    }

    private static bool IsInRace(SessionState session, Guid pilotId)
        => session.Races.Any(race => race.Status != OpenPracticeRaceStatus.Cancelled && race.Pilots.Any(pilot => pilot.PilotId == pilotId));

    private void QueueRaces(Guid sessionId)
    {
        if (TryGetTrackedSession(sessionId, null, out _))
        {
            _racesToLoad[sessionId] = 0;
            SignalLoad();
        }
    }

    private void SetLastDetection(Guid sessionId, Guid trackId, Guid pilotId, PilotLastDetection? lastDetection)
    {
        // While loading, the pilot's timing (and with it their last detection) is reloaded after, as the change comes with a
        // timing change.
        if (TryGetTrackedSession(sessionId, trackId, out SessionState? session) && session.IsLoaded)
        {
            session.LastDetections[pilotId] = lastDetection;
            RaiseChanged(new TimingChange(sessionId, pilotId, TimingData.LastDetection));
        }
    }

    private void SetLapTimeOverride(Guid sessionId, Guid pilotId, Func<PilotLapTimeOverrides, PilotLapTimeOverrides> change)
    {
        if (!TryGetTrackedSession(sessionId, null, out SessionState? session))
        {
            return;
        }
        if (session.IsLoading)
        {
            session.LapTimeOverridesChangedWhileLoading = true;
            return;
        }

        session.LapTimeOverrides.AddOrUpdate(pilotId, id => change(new PilotLapTimeOverrides(id, null, null)), (_, existing) => change(existing));
        RaiseChanged(new TimingChange(sessionId, pilotId, TimingData.LapTimeOverrides));
    }

    private Task OnReconnected(string? connectionId)
    {
        // Reload every session being kept up to date. They keep serving what they have until the reload is done.
        foreach (Guid sessionId in _sessions.Keys)
        {
            _sessionsToLoad[sessionId] = 0;
        }
        SignalLoad();
        return Task.CompletedTask;
    }

    #endregion

    #region Loading

    private async Task LoadActiveSessionAsync(CancellationToken cancellationToken)
    {
        // Wait for the connection so no change made between loading and connecting is missed. Without one there are no
        // changes to follow, but the current state is still worth having.
        try
        {
            await _integrationEventClient.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"TimingService couldn't connect to the server's events: {ex.Message}");
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                Session? activeSession = await scope.ServiceProvider.GetRequiredService<ISessionQueryHandler>().GetActiveSession().ConfigureAwait(false);
                if (activeSession?.Type == SessionType.OpenPractice)
                {
                    GetSession(activeSession.Id);
                }
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.WriteLine($"TimingService failed to find the active session: {ex.Message}");
                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void SignalLoad()
    {
        // At most one signal is outstanding; the load loop picks up everything queued when it wakes.
        try
        {
            _loadSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private async Task ProcessLoadsAsync(CancellationToken cancellationToken)
    {
        try
        {
            DateTime lastRoundUtc = DateTime.MinValue;
            while (!cancellationToken.IsCancellationRequested)
            {
                await _loadSignal.WaitAsync(cancellationToken).ConfigureAwait(false);

                // A session nothing has loaded yet is loaded straight away; anything else waits out the gap since the last round.
                TimeSpan wait = lastRoundUtc + MinimumLoadInterval - DateTime.UtcNow;
                if (wait > TimeSpan.Zero && !_sessions.Values.Any(x => !x.IsLoaded && _sessionsToLoad.ContainsKey(x.SessionId)))
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                // Whole sessions first, so the changes queued while they loaded are loaded after them.
                bool succeeded = await LoadSessionsAsync().ConfigureAwait(false);
                succeeded &= await LoadLapTimeOverridesAsync().ConfigureAwait(false);
                succeeded &= await LoadPilotTimingAsync().ConfigureAwait(false);
                succeeded &= await LoadRacesAsync().ConfigureAwait(false);
                // From the end of the round, so a slow load doesn't use up the gap
                lastRoundUtc = DateTime.UtcNow;

                if (!succeeded)
                {
                    // What failed is still queued; try again shortly.
                    await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                    SignalLoad();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<bool> LoadSessionsAsync()
    {
        bool succeeded = true;
        foreach (Guid sessionId in TakeAll(_sessionsToLoad))
        {
            SessionState session = _sessions[sessionId];
            session.IsLoading = true;
            session.LapTimeOverridesChangedWhileLoading = false;
            try
            {
                if (!session.TrackId.HasValue)
                {
                    OpenPracticeSession? openPracticeSession = await QueryAsync(x => x.GetByIdAsync(sessionId)).ConfigureAwait(false);
                    if (openPracticeSession == null)
                    {
                        // Not an open practice session, so it has no timing.
                        session.IsLoaded = true;
                        RaiseChanged(new TimingChange(sessionId, null, TimingData.All));
                        continue;
                    }
                    session.TrackId = openPracticeSession.TrackId;
                }

                Guid trackId = session.TrackId.Value;
                SessionTimingInformation timing = await QueryAsync(x => x.GetTimingInformation(sessionId, trackId)).ConfigureAwait(false);
                IReadOnlyList<OpenPracticeRace> races = await QueryAsync(x => x.GetSessionRaces(sessionId)).ConfigureAwait(false);
                IReadOnlyList<PilotLapTimeOverrides> lapTimeOverrides = await QueryAsync(x => x.GetSessionLapTimeOverrides(sessionId)).ConfigureAwait(false);
                Track? track = await QueryTrackAsync(trackId).ConfigureAwait(false);

                ApplySessionTiming(session, timing);
                ApplyRaces(session, races);
                ApplyLapTimeOverrides(session, lapTimeOverrides);
                session.Track = track;
                session.IsLoaded = true;
                RaiseChanged(new TimingChange(sessionId, null, TimingData.All));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TimingService failed to load session {sessionId}: {ex.Message}");
                _sessionsToLoad[sessionId] = 0;
                succeeded = false;
            }
            finally
            {
                session.IsLoading = false;
            }

            if (session.LapTimeOverridesChangedWhileLoading)
            {
                _lapTimeOverridesToLoad[sessionId] = 0;
            }
        }
        return succeeded;
    }

    private async Task<bool> LoadLapTimeOverridesAsync()
    {
        bool succeeded = true;
        foreach (Guid sessionId in TakeAll(_lapTimeOverridesToLoad))
        {
            SessionState session = _sessions[sessionId];
            if (!session.IsLoaded)
            {
                continue;
            }
            try
            {
                ApplyLapTimeOverrides(session, await QueryAsync(x => x.GetSessionLapTimeOverrides(sessionId)).ConfigureAwait(false));
                RaiseChanged(new TimingChange(sessionId, null, TimingData.LapTimeOverrides));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TimingService failed to load lap time limits for session {sessionId}: {ex.Message}");
                _lapTimeOverridesToLoad[sessionId] = 0;
                succeeded = false;
            }
        }
        return succeeded;
    }

    private async Task<bool> LoadPilotTimingAsync()
    {
        bool succeeded = true;
        foreach (IGrouping<Guid, Guid> changed in TakeAll(_pilotTimingToLoad).GroupBy(x => x.SessionId, x => x.PilotId))
        {
            SessionState session = _sessions[changed.Key];
            // A session that failed to load is loaded whole when it's retried.
            if (!session.IsLoaded || !session.TrackId.HasValue)
            {
                continue;
            }

            Guid sessionId = session.SessionId;
            Guid trackId = session.TrackId.Value;
            List<Guid> pilotIds = changed.ToList();
            if (pilotIds.Count > MaximumPilotLoads)
            {
                // When many pilots changed at once (e.g. the session's lap limits changed), one load of the whole session beats a
                // load per pilot.
                try
                {
                    ApplySessionTiming(session, await QueryAsync(x => x.GetTimingInformation(sessionId, trackId)).ConfigureAwait(false));
                    RaiseChanged(new TimingChange(sessionId, null, TimingData.PilotTiming | TimingData.LastDetection));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"TimingService failed to load timing for session {sessionId}: {ex.Message}");
                    foreach (Guid pilotId in pilotIds)
                    {
                        _pilotTimingToLoad[(sessionId, pilotId)] = 0;
                    }
                    succeeded = false;
                }
                continue;
            }

            // A few pilots, such as the ones who just passed the gate: just their timing, which is a fraction of the session's.
            foreach (Guid pilotId in pilotIds)
            {
                try
                {
                    ApplyPilotTiming(session, pilotId, await QueryAsync(x => x.GetTimingInformation(sessionId, trackId, pilotId)).ConfigureAwait(false));
                    RaiseChanged(new TimingChange(sessionId, pilotId, TimingData.PilotTiming | TimingData.LastDetection));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"TimingService failed to load timing for pilot {pilotId} in session {sessionId}: {ex.Message}");
                    _pilotTimingToLoad[(sessionId, pilotId)] = 0;
                    succeeded = false;
                }
            }
        }
        return succeeded;
    }

    private async Task<bool> LoadRacesAsync()
    {
        bool succeeded = true;
        foreach (Guid sessionId in TakeAll(_racesToLoad))
        {
            SessionState session = _sessions[sessionId];
            if (!session.IsLoaded)
            {
                continue;
            }
            try
            {
                ApplyRaces(session, await QueryAsync(x => x.GetSessionRaces(sessionId)).ConfigureAwait(false));
                RaiseChanged(new TimingChange(sessionId, null, TimingData.Races));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TimingService failed to load races for session {sessionId}: {ex.Message}");
                _racesToLoad[sessionId] = 0;
                succeeded = false;
            }
        }
        return succeeded;
    }

    private void ApplySessionTiming(SessionState session, SessionTimingInformation timing)
    {
        // Pilots held that aren't in it no longer have any detections in the session.
        foreach (Guid pilotId in session.PilotTiming.Keys.Where(x => !timing.PilotDetections.ContainsKey(x)).ToList())
        {
            ApplyPilotTiming(session, pilotId, NoTiming);
        }
        foreach ((Guid pilotId, IDictionary<Guid, Detection> detections) in timing.PilotDetections)
        {
            ApplyPilotTiming(session, pilotId, new SessionPilotTimingInfo(
                timing.Moments.TryGetValue(pilotId, out IEnumerable<TimingMoment>? moments) ? moments : [],
                detections,
                timing.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? lapGroups) ? lapGroups : [],
                timing.PilotLapRecords.TryGetValue(pilotId, out IDictionary<uint, OpenPracticeLapRecord>? records) ? records : new Dictionary<uint, OpenPracticeLapRecord>(),
                timing.PilotLastLapGateDetections != null && timing.PilotLastLapGateDetections.TryGetValue(pilotId, out Guid lastLapGateDetectionId) ? lastLapGateDetectionId : null));
        }
        session.Timing = timing;
    }

    private void ApplyPilotTiming(SessionState session, Guid pilotId, SessionPilotTimingInfo timing)
    {
        session.PilotTiming[pilotId] = timing;
        session.Timing = null;

        // A newer change is queued for the pilot, so the last detection its event carried is fresher than what was just read.
        if (!_pilotTimingToLoad.ContainsKey((session.SessionId, pilotId)))
        {
            Detection? lastDetection = timing.GetLastLapGateDetection();
            session.LastDetections[pilotId] = lastDetection == null ? null : new PilotLastDetection(lastDetection.Id, lastDetection.UtcTime);
        }
    }

    private void ApplyRaces(SessionState session, IReadOnlyList<OpenPracticeRace> races)
    {
        if (races.Count > 0)
        {
            ServerClockOffset = races[^1].AsOfUtcTime - DateTime.UtcNow;
        }
        session.Races = races;
    }

    private static void ApplyLapTimeOverrides(SessionState session, IReadOnlyList<PilotLapTimeOverrides> lapTimeOverrides)
    {
        session.LapTimeOverrides.Clear();
        foreach (PilotLapTimeOverrides pilot in lapTimeOverrides)
        {
            session.LapTimeOverrides[pilot.PilotId] = pilot;
        }
    }

    private static List<TKey> TakeAll<TKey>(ConcurrentDictionary<TKey, byte> queued) where TKey : notnull
    {
        List<TKey> taken = new();
        foreach (TKey key in queued.Keys)
        {
            if (queued.TryRemove(key, out _))
            {
                taken.Add(key);
            }
        }
        return taken;
    }

    private async Task<Track?> QueryTrackAsync(Guid trackId)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITrackQueryHandler>().GetTrack(trackId).ConfigureAwait(false);
    }

    private async Task<T> QueryAsync<T>(Func<ITimingQueryHandler, Task<T>> query)
    {
        // ITimingQueryHandler is scoped, so resolve it from a short-lived scope rather than capturing it in this singleton.
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        ITimingQueryHandler timingQueryHandler = scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>();
        return await query(timingQueryHandler).ConfigureAwait(false);
    }

    #endregion

    /// <summary>Calls each handler in turn so one that throws doesn't stop the others hearing about the change.</summary>
    private void RaiseChanged(TimingChange change)
    {
        Action<TimingChange>? handlers = Changed;
        if (handlers == null)
        {
            return;
        }

        foreach (Action<TimingChange> handler in handlers.GetInvocationList().Cast<Action<TimingChange>>())
        {
            try
            {
                handler(change);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TimingService change handler failed: {ex}");
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _integrationEventClient.Connection.Reconnected -= OnReconnected;
        _cts.Cancel();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
