using System.Threading.Channels;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware;
using NaeTime.Hardware.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using RssiValue = NaeTime.Hardware.RssiValue;

namespace NaeTime.Client.BlazorWebApp.Rssi;

/// <summary>
/// Keeps the RSSI readings from the lanes in use so they can be reviewed later:
/// <list type="bullet">
/// <item>Every reading from an impromptu race's lanes, from its countdown starting until it finishes or is cancelled. They're kept until
/// the race's readings are deleted.</item>
/// <item>While an open practice session is active, readings from its enabled lanes, kept for <see cref="PracticeBufferLength"/>.</item>
/// </list>
/// Readings from any other lane, or with no session active, aren't kept. Readings are held in memory and written in batches so the
/// database isn't written to for every reading.
/// </summary>
internal sealed class RssiRecorder : BackgroundService, IRssiConsumer
{
    private static readonly TimeSpan _flushInterval = TimeSpan.FromSeconds(2);
    // Picks up a race whose countdown event was missed (such as one already running at start up) and lets go of one whose end was missed.
    private static readonly TimeSpan _raceCheckInterval = TimeSpan.FromSeconds(30);
    private const int _maximumBatchSize = 10_000;
    // Enough for minutes of readings from every lane, should the database fall behind; any more are dropped rather than run out of memory.
    private const int _maximumPendingReadings = 1_000_000;

    private readonly RssiStore _store;
    private readonly IEventChannel _eventChannel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RssiRecorder> _logger;
    private readonly Channel<RecordedRssi> _pending;
    // Pass detection levels (about as many as readings) and peaks, kept with the readings the same way.
    private readonly Channel<RecordedDetection> _pendingDetection;
    private readonly Channel<RecordedPeak> _pendingPeaks;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    // Races whose readings were deleted while they were running, so they aren't picked up and recorded again.
    private readonly HashSet<Guid> _deletedRaces = new();
    private readonly object _raceLock = new();

    private volatile PracticeRecording? _practice;
    private volatile RaceRecording? _race;
    private long _droppedReadings;
    // Ticks of PracticeBufferLength, so it can be read and set without a lock.
    private long _practiceBufferLengthTicks = RssiStorage.DefaultPracticeBufferLength.Ticks;

    /// <summary>How long open practice readings are kept for. Stored in the RSSI database, so it's kept across restarts.</summary>
    public TimeSpan PracticeBufferLength => TimeSpan.FromTicks(Interlocked.Read(ref _practiceBufferLengthTicks));

    public RssiRecorder(RssiStore store, IEventChannel eventChannel, IServiceScopeFactory scopeFactory, ILogger<RssiRecorder> logger)
    {
        _store = store;
        _eventChannel = eventChannel;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _pending = Channel.CreateBounded<RecordedRssi>(
            new BoundedChannelOptions(_maximumPendingReadings) { FullMode = BoundedChannelFullMode.DropWrite },
            _ => Interlocked.Increment(ref _droppedReadings));
        _pendingDetection = Channel.CreateBounded<RecordedDetection>(
            new BoundedChannelOptions(_maximumPendingReadings) { FullMode = BoundedChannelFullMode.DropWrite },
            _ => Interlocked.Increment(ref _droppedReadings));
        _pendingPeaks = Channel.CreateBounded<RecordedPeak>(
            new BoundedChannelOptions(_maximumPendingReadings) { FullMode = BoundedChannelFullMode.DropWrite },
            _ => Interlocked.Increment(ref _droppedReadings));
    }

    /// <summary>The timers and lanes being recorded for a session's open practice buffer.</summary>
    private sealed record PracticeRecording(Guid SessionId, IReadOnlySet<Guid> TimerIds, IReadOnlySet<byte> Lanes)
    {
        public bool Records(Guid timerId, byte lane) => TimerIds.Contains(timerId) && Lanes.Contains(lane);
    }

    /// <summary>The timers and lanes being recorded for a race.</summary>
    private sealed record RaceRecording(Guid SessionId, Guid RaceId, IReadOnlySet<Guid> TimerIds, IReadOnlySet<byte> Lanes)
    {
        public bool Records(Guid timerId, byte lane) => TimerIds.Contains(timerId) && Lanes.Contains(lane);
    }

    /// <summary>
    /// Where something from the timer's lane is kept: the race being recorded, the open practice buffer, or nowhere (false).
    /// </summary>
    private bool TryGetRecording(Guid timerId, byte lane, out Guid sessionId, out Guid? raceId)
    {
        RaceRecording? race = _race;
        if (race is not null && race.Records(timerId, lane))
        {
            sessionId = race.SessionId;
            raceId = race.RaceId;
            return true;
        }

        PracticeRecording? practice = _practice;
        if (practice is not null && practice.Records(timerId, lane))
        {
            sessionId = practice.SessionId;
            raceId = null;
            return true;
        }

        sessionId = Guid.Empty;
        raceId = null;
        return false;
    }

    /// <summary>
    /// Called for every reading as it arrives, so it only decides whether the reading is kept and queues it.
    /// </summary>
    public void HandleRssi(RssiValue value)
    {
        if (TryGetRecording(value.TimerId, value.Lane, out Guid sessionId, out Guid? raceId))
        {
            _pending.Writer.TryWrite(new RecordedRssi(sessionId, raceId, value));
        }
    }

    public void HandleLaneDetection(LaneDetectionState state)
    {
        if (TryGetRecording(state.TimerId, state.Lane, out Guid sessionId, out Guid? raceId))
        {
            _pendingDetection.Writer.TryWrite(new RecordedDetection(sessionId, raceId, state));
        }
    }

    public void HandleLanePeak(LanePeak peak)
    {
        if (TryGetRecording(peak.TimerId, peak.Lane, out Guid sessionId, out Guid? raceId))
        {
            _pendingPeaks.Writer.TryWrite(new RecordedPeak(sessionId, raceId, peak));
        }
    }

    /// <summary>
    /// Deletes the race's readings, including any still waiting to be written. A running race stops being recorded.
    /// </summary>
    public async Task DeleteRaceAsync(Guid raceId, CancellationToken cancellationToken = default)
    {
        lock (_raceLock)
        {
            _deletedRaces.Add(raceId);
            if (_race?.RaceId == raceId)
            {
                _race = null;
            }
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Write what's waiting first, so none of the race's readings are written after it's deleted.
            WritePending();
            int deleted = _store.DeleteRace(raceId);
            _logger.LogInformation("Deleted {Count} RSSI readings for race {RaceId}", deleted, raceId);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Sets how long open practice readings are kept for, and stores it. Shortening it deletes the older readings straight away and
    /// gives their space back.
    /// </summary>
    public async Task SetPracticeBufferLengthAsync(TimeSpan length, CancellationToken cancellationToken = default)
    {
        if (length < RssiStorage.MinimumPracticeBufferLength || length > RssiStorage.MaximumPracticeBufferLength)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length,
                $"The open practice RSSI buffer must be between {RssiStorage.MinimumPracticeBufferLength} and {RssiStorage.MaximumPracticeBufferLength}.");
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _store.SetPracticeBufferLength(length);
            TimeSpan previous = PracticeBufferLength;
            Interlocked.Exchange(ref _practiceBufferLengthTicks, length.Ticks);
            if (length < previous)
            {
                _store.DeleteBufferedBefore(DateTime.UtcNow - length);
                _store.Vacuum();
            }
        }
        finally
        {
            _writeLock.Release();
        }
        _logger.LogInformation("Open practice RSSI is now kept for {Length}", length);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Don't hold up the host starting.
        await Task.Yield();

        try
        {
            _store.Initialise();
            if (_store.GetPracticeBufferLength() is TimeSpan length)
            {
                Interlocked.Exchange(ref _practiceBufferLengthTicks, length.Ticks);
            }
        }
        catch (Exception ex)
        {
            // Losing RSSI recording mustn't take timing down with it. Nothing is queued as no lanes are being recorded yet.
            _logger.LogError(ex, "Couldn't open the RSSI database, so RSSI readings won't be kept");
            return;
        }

        // Subscribe before looking at the current state so no change is missed in between.
        Task listening = Task.WhenAll(
            Listen<SessionActivated>(_ => RefreshPracticeAsync(), stoppingToken),
            Listen<SessionDeactivated>(_ => RefreshPracticeAsync(), stoppingToken),
            Listen<RaceCountdownStarted>(StartRaceAsync, stoppingToken),
            Listen<RaceFinished>(x => StopRace(x.RaceId), stoppingToken),
            Listen<RaceCancelled>(x => StopRace(x.RaceId), stoppingToken));

        await RunSafelyAsync(RefreshPracticeAsync, "find the active session's lanes");
        await RunSafelyAsync(CheckRaceAsync, "check for a running race");
        DateTime nextRaceCheck = DateTime.UtcNow + _raceCheckInterval;

        using PeriodicTimer timer = new(_flushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                // Lanes are enabled and timers added to tracks without an integration event, so keep the lanes in step as we go.
                await RunSafelyAsync(RefreshPracticeAsync, "find the active session's lanes");
                if (DateTime.UtcNow >= nextRaceCheck)
                {
                    nextRaceCheck = DateTime.UtcNow + _raceCheckInterval;
                    await RunSafelyAsync(CheckRaceAsync, "check for a running race");
                }
                await RunSafelyAsync(() => FlushAsync(stoppingToken), "store RSSI readings");
            }
        }
        catch (OperationCanceledException)
        {
        }

        // Keep what's been recorded when shutting down.
        await RunSafelyAsync(() => FlushAsync(CancellationToken.None), "store RSSI readings");

        try
        {
            await listening.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task FlushAsync(CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WritePending();
            _store.DeleteBufferedBefore(DateTime.UtcNow - PracticeBufferLength);
        }
        finally
        {
            _writeLock.Release();
        }

        long dropped = Interlocked.Exchange(ref _droppedReadings, 0);
        if (dropped > 0)
        {
            _logger.LogWarning("Dropped {Count} RSSI readings because they couldn't be stored fast enough", dropped);
        }
    }

    /// <summary>Writes the readings waiting to be stored. Only call while holding <see cref="_writeLock"/>.</summary>
    private void WritePending()
    {
        List<RecordedRssi> batch = new(Math.Min(_pending.Reader.Count, _maximumBatchSize));
        while (_pending.Reader.TryRead(out RecordedRssi reading))
        {
            batch.Add(reading);
            if (batch.Count == _maximumBatchSize)
            {
                _store.Add(batch);
                batch.Clear();
            }
        }
        _store.Add(batch);

        List<RecordedDetection> levels = new(Math.Min(_pendingDetection.Reader.Count, _maximumBatchSize));
        while (_pendingDetection.Reader.TryRead(out RecordedDetection level))
        {
            levels.Add(level);
            if (levels.Count == _maximumBatchSize)
            {
                _store.AddDetection(levels);
                levels.Clear();
            }
        }
        _store.AddDetection(levels);

        List<RecordedPeak> peaks = new();
        while (_pendingPeaks.Reader.TryRead(out RecordedPeak peak))
        {
            peaks.Add(peak);
        }
        _store.AddPeaks(peaks);
    }

    private async Task RefreshPracticeAsync()
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        Session? active = await scope.ServiceProvider.GetRequiredService<ISessionQueryHandler>().GetActiveSession().ConfigureAwait(false);
        if (active is null || active.Type != SessionType.OpenPractice)
        {
            _practice = null;
            return;
        }

        OpenPracticeSession? session = await scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>().GetByIdAsync(active.Id).ConfigureAwait(false);
        if (session is null)
        {
            _practice = null;
            return;
        }

        IReadOnlySet<Guid> timerIds = await GetTrackTimersAsync(scope, session.TrackId).ConfigureAwait(false);
        HashSet<byte> lanes = session.Lanes.Where(x => x.IsEnabled).Select(x => x.Lane).ToHashSet();
        _practice = new PracticeRecording(session.Id, timerIds, lanes);
    }

    private async Task StartRaceAsync(RaceCountdownStarted started)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IReadOnlySet<Guid> timerIds = await GetTrackTimersAsync(scope, started.TrackId).ConfigureAwait(false);
        RaceRecording race = new(started.SessionId, started.RaceId, timerIds, started.Lanes.Select(x => x.Lane).ToHashSet());
        lock (_raceLock)
        {
            if (!_deletedRaces.Contains(started.RaceId))
            {
                _race = race;
            }
        }
    }

    private Task StopRace(Guid raceId)
    {
        lock (_raceLock)
        {
            if (_race?.RaceId == raceId)
            {
                _race = null;
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops recording a race that has ended, and starts recording the active session's running race if it isn't being already.
    /// A race picked up late has the readings already in the open practice buffer from its lanes since its countdown moved into it.
    /// </summary>
    private async Task CheckRaceAsync()
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        ITimingQueryHandler timing = scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>();

        RaceRecording? current = _race;
        if (current is not null)
        {
            OpenPracticeRace? recorded = await timing.GetRace(current.RaceId).ConfigureAwait(false);
            if (recorded is null || !recorded.IsInProgress)
            {
                await StopRace(current.RaceId).ConfigureAwait(false);
            }
            return;
        }

        Session? active = await scope.ServiceProvider.GetRequiredService<ISessionQueryHandler>().GetActiveSession().ConfigureAwait(false);
        if (active is null || active.Type != SessionType.OpenPractice)
        {
            return;
        }

        OpenPracticeRace? race = await timing.GetLatestRace(active.Id).ConfigureAwait(false);
        OpenPracticeSession? session = await timing.GetByIdAsync(active.Id).ConfigureAwait(false);
        if (race is null || !race.IsInProgress || session is null)
        {
            return;
        }

        IReadOnlySet<Guid> timerIds = await GetTrackTimersAsync(scope, session.TrackId).ConfigureAwait(false);
        RaceRecording recording = new(race.SessionId, race.RaceId, timerIds, race.Pilots.Select(x => x.Lane).ToHashSet());
        lock (_raceLock)
        {
            if (_race is not null || _deletedRaces.Contains(race.RaceId))
            {
                return;
            }
            _race = recording;
        }

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            WritePending();
            int moved = _store.AssignBufferedToRace(race.SessionId, race.RaceId, recording.TimerIds.ToList(), recording.Lanes.ToList(), race.StartUtcTime - race.Countdown);
            _logger.LogInformation("Recording RSSI for race {RaceId}, which was already running; kept {Count} earlier readings", race.RaceId, moved);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task<IReadOnlySet<Guid>> GetTrackTimersAsync(IServiceScope scope, Guid trackId)
    {
        Track? track = await scope.ServiceProvider.GetRequiredService<ITrackQueryHandler>().GetTrack(trackId).ConfigureAwait(false);
        return track?.Detectors.Select(x => x.Id).ToHashSet() ?? new HashSet<Guid>();
    }

    private Task Listen<T>(Func<T, Task> handler, CancellationToken token)
        => _eventChannel.On<T>(x => RunSafelyAsync(() => handler(x), $"handle {typeof(T).Name}"), token);

    private async Task RunSafelyAsync(Func<Task> action, string description)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RSSI recorder failed to {Description}", description);
        }
    }
}
