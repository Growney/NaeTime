using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class TimingService : IAsyncDisposable
{
    private readonly IEventChannel _eventChannel;
    private readonly ITimingQueryHandler _timingQueryHandler;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<(Guid SessionId, Guid TrackId), SessionTimingInformation> _cache = new();

    public event Action<PilotsMostRecentDetectionChanged>? OnPilotsMostRecentDetectionChanged;
    public event Action<PilotsTimingChanged>? OnPilotsTimingChanged;

    public TimingService(IEventChannel eventChannel, ITimingQueryHandler timingQueryHandler)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _timingQueryHandler = timingQueryHandler ?? throw new ArgumentNullException(nameof(timingQueryHandler));

        _ = ListenForIntegrationEventsAsync(_cts.Token);
    }

    public async Task<SessionTimingInformation> GetTimingInformationAsync(Guid sessionId, Guid trackId)
    {
        if (_cache.TryGetValue((sessionId, trackId), out SessionTimingInformation? cached))
        {
            return cached;
        }

        return await RefreshTimingInformationAsync(sessionId, trackId).ConfigureAwait(false);
    }

    public async Task<SessionPilotTimingInfo> GetTimingInformationAsync(Guid sessionId, Guid trackId, Guid pilotId)
    {
        SessionTimingInformation session = await GetTimingInformationAsync(sessionId, trackId).ConfigureAwait(false);
        return ToPilotTimingInfo(session, pilotId);
    }

    public async Task<Detection?> GetPilotLastDetectionAsync(Guid sessionId, Guid trackId, Guid pilotId)
    {
        SessionTimingInformation session = await GetTimingInformationAsync(sessionId, trackId).ConfigureAwait(false);
        if (!session.PilotDetections.TryGetValue(pilotId, out IDictionary<Guid, Detection>? detections) || detections.Count == 0)
        {
            return null;
        }

        return detections.Values.OrderBy(detection => detection.UtcTime).LastOrDefault();
    }

    private async Task<SessionTimingInformation> RefreshTimingInformationAsync(Guid sessionId, Guid trackId)
    {
        SessionTimingInformation timingInformation = await _timingQueryHandler.GetTimingInformation(sessionId, trackId).ConfigureAwait(false);
        _cache[(sessionId, trackId)] = timingInformation;
        return timingInformation;
    }

    private static SessionPilotTimingInfo ToPilotTimingInfo(SessionTimingInformation session, Guid pilotId)
    {
        IEnumerable<TimingMoment> moments = session.Moments.TryGetValue(pilotId, out IEnumerable<TimingMoment>? pilotMoments)
            ? pilotMoments
            : Enumerable.Empty<TimingMoment>();
        IDictionary<Guid, Detection> detections = session.PilotDetections.TryGetValue(pilotId, out IDictionary<Guid, Detection>? pilotDetections)
            ? pilotDetections
            : new Dictionary<Guid, Detection>();
        IEnumerable<IEnumerable<OpenPracticeLap>> lapGroups = session.PilotLapGroups.TryGetValue(pilotId, out IEnumerable<IEnumerable<OpenPracticeLap>>? pilotLapGroups)
            ? pilotLapGroups
            : Enumerable.Empty<IEnumerable<OpenPracticeLap>>();
        IDictionary<uint, OpenPracticeLapRecord> lapRecords = session.PilotLapRecords.TryGetValue(pilotId, out IDictionary<uint, OpenPracticeLapRecord>? pilotLapRecords)
            ? pilotLapRecords
            : new Dictionary<uint, OpenPracticeLapRecord>();

        return new SessionPilotTimingInfo(moments, detections, lapGroups, lapRecords);
    }

    private async Task ListenForIntegrationEventsAsync(CancellationToken cancellationToken)
    {
        // A single subscription handles every event type here: the shared channel hands
        // each envelope to exactly one waiting reader, so subscribing per event type would
        // race against itself and silently drop events meant for the other subscriptions.
        try
        {
            await foreach (object @event in _eventChannel.SubscribeAsync<object>(cancellationToken).ConfigureAwait(false))
            {
                switch (@event)
                {
                    case SessionTimingChanged sessionTimingChanged:
                        await RefreshTimingInformationAsync(sessionTimingChanged.SessionId, sessionTimingChanged.TrackId).ConfigureAwait(false);
                        break;
                    case PilotsMostRecentDetectionChanged pilotsMostRecentDetectionChanged:
                        OnPilotsMostRecentDetectionChanged?.Invoke(pilotsMostRecentDetectionChanged);
                        break;
                    case PilotsTimingChanged pilotsTimingChanged:
                        OnPilotsTimingChanged?.Invoke(pilotsTimingChanged);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }
}
