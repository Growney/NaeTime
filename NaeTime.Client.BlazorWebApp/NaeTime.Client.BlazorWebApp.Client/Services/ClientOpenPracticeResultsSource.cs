using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Statistics.Pages;

namespace NaeTime.Client.BlazorWebApp.Client.Services;

/// <summary>
/// The client's data for the shared open practice results pages: timing and races from the <see cref="TimingService"/>, the session
/// and pilots from the server, and session changes from the server's integration events.
/// </summary>
public sealed class ClientOpenPracticeResultsSource : IOpenPracticeResultsSource, IDisposable
{
    private readonly TimingService _timingService;
    private readonly ITimingQueryHandler _timingQueryHandler;
    private readonly IPilotQueryHandler _pilotQueryHandler;
    private readonly CancellationTokenSource _cancellationTokenSource = new();

    public event Action<OpenPracticeResultsChange>? Changed;

    public ClientOpenPracticeResultsSource(TimingService timingService, ITimingQueryHandler timingQueryHandler, IPilotQueryHandler pilotQueryHandler, IEventChannel eventChannel)
    {
        _timingService = timingService;
        _timingQueryHandler = timingQueryHandler;
        _pilotQueryHandler = pilotQueryHandler;

        _timingService.Changed += OnTimingChanged;
        // A pilot given a lane may be new to the session.
        _ = eventChannel.On<SessionLanePilotChanged>(x =>
        {
            Changed?.Invoke(new OpenPracticeResultsChange(x.SessionId, OpenPracticeResultsData.Session));
            return Task.CompletedTask;
        }, _cancellationTokenSource.Token);
    }

    public Task<OpenPracticeSession?> GetSession(Guid sessionId) => _timingQueryHandler.GetByIdAsync(sessionId);
    public Task<IEnumerable<Pilot>> GetPilots(Guid sessionId) => _pilotQueryHandler.GetAllPilots();
    public SessionTimingInformation? GetSessionTiming(Guid sessionId) => _timingService.GetSessionTiming(sessionId);
    public IReadOnlyList<OpenPracticeRace>? GetSessionRaces(Guid sessionId) => _timingService.GetSessionRaces(sessionId);

    public string GetSessionResultsHref(Guid sessionId) => $"/open-practice/{sessionId}/results";
    public string GetPilotResultsHref(Guid sessionId, Guid pilotId) => $"/open-practice/{sessionId}/pilot/{pilotId}";
    public DateTime ToDisplayTime(Guid sessionId, DateTime utcTime) => utcTime.ToLocalTime();

    private void OnTimingChanged(TimingChange change)
    {
        OpenPracticeResultsData data = OpenPracticeResultsData.None;
        if (change.Affects(change.SessionId, TimingData.PilotTiming))
        {
            data |= OpenPracticeResultsData.Timing;
        }
        if (change.Affects(change.SessionId, TimingData.Races))
        {
            data |= OpenPracticeResultsData.Races;
        }
        if (data != OpenPracticeResultsData.None)
        {
            Changed?.Invoke(new OpenPracticeResultsChange(change.SessionId, data));
        }
    }

    public void Dispose()
    {
        _timingService.Changed -= OnTimingChanged;
        _cancellationTokenSource.Cancel();
        _cancellationTokenSource.Dispose();
    }
}
