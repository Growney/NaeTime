using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

public class TimingService : IAsyncDisposable
{
    private readonly IEventChannel _eventChannel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly CancellationTokenSource _cts = new();

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, SessionPilotTimingInfo>>> _sessionTrackPilotTimingInfo = new();

    public event Action<PilotsMostRecentDetectionChanged>? OnPilotsMostRecentDetectionChanged;
    public event Action<PilotsTimingChanged>? OnPilotsTimingChanged;

    public TimingService(IEventChannel eventChannel, IServiceScopeFactory scopeFactory)
    {
        _eventChannel = eventChannel ?? throw new ArgumentNullException(nameof(eventChannel));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

        _ = ListenForIntegrationEventsAsync(_cts.Token);
    }

    public SessionPilotTimingInfo? GetPilotsTrackSessionTimingInformation(Guid sessionId, Guid trackId, Guid pilotId)
    {
        if(!_sessionTrackPilotTimingInfo.TryGetValue(sessionId, out var sessionInfo))
        {
            return null;
        }

        if(!sessionInfo.TryGetValue(trackId, out var trackInfo))
        {
            return null;
        }

        if(!trackInfo.TryGetValue(pilotId, out var pilotInfo))
        {
            return null;
        }

        return pilotInfo;
    }

    public Detection? GetPilotLastDetectionAsync(Guid sessionId, Guid trackId, Guid pilotId)
    {
        SessionPilotTimingInfo? session = GetPilotsTrackSessionTimingInformation(sessionId, trackId, pilotId);

        return session?.Detections.OrderBy(x => x.UtcTime).LastOrDefault();
    }

    private async Task RefreshPilotsTrackSessionTimingInfo(Guid sessionId, Guid trackId, Guid pilotId)
    {
        // ITimingQueryHandler is scoped, so resolve it from a short-lived scope rather than
        // capturing it in this singleton.
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        ITimingQueryHandler timingQueryHandler = scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>();

        SessionPilotTimingInfo timingInformation = await timingQueryHandler.GetTimingInformation(sessionId, trackId, pilotId).ConfigureAwait(false);

        var trackInfo = _sessionTrackPilotTimingInfo.GetOrAdd(sessionId, (key) => new ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, SessionPilotTimingInfo>>());
        var pilotInfo = trackInfo.GetOrAdd(trackId, (key) => new ConcurrentDictionary<Guid, SessionPilotTimingInfo>());

        pilotInfo.AddOrUpdate(pilotId,
            (key) => timingInformation,
            (key, existing) => timingInformation);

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
                    case PilotsTimingChanged pilotsTimingChanged:
                        await RefreshPilotsTrackSessionTimingInfo(pilotsTimingChanged.SessionId, pilotsTimingChanged.TrackId, pilotsTimingChanged.PilotId);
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
