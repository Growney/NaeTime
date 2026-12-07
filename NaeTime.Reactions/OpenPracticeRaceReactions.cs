using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.Frequency;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;

namespace NaeTime.Reactions;

internal class OpenPracticeRaceReactions
{
    // Reactions can be replayed after a restart; don't call out a race that is long over.
    private static readonly TimeSpan _staleAnnouncementAge = TimeSpan.FromMinutes(1);

    private readonly IOpenPracticeCommandHandler _openPracticeCommandHandler;
    private readonly ITimingQueryHandler _timingQueryHandler;
    private readonly IPilotProjection _pilotProjection;
    private readonly IEventChannel _eventChannel;

    public OpenPracticeRaceReactions(IOpenPracticeCommandHandler openPracticeCommandHandler, ITimingQueryHandler timingQueryHandler, IPilotProjection pilotProjection, IEventChannel eventChannel)
    {
        _openPracticeCommandHandler = openPracticeCommandHandler;
        _timingQueryHandler = timingQueryHandler;
        _pilotProjection = pilotProjection;
        _eventChannel = eventChannel;
    }

    /// <summary>
    /// Puts each race pilot in their lane on their chosen frequency, so the detections in each lane are timed for the right pilot.
    /// </summary>
    private async Task When(OpenPracticeRaceConfigured configured)
    {
        // Don't rearrange the lanes for a race that's already over if this is replayed after a restart.
        OpenPracticeRace? race = await _timingQueryHandler.GetRace(configured.RaceId);
        if (race is not null && !race.IsInProgress)
        {
            return;
        }

        OpenPracticeSession? session = await _timingQueryHandler.GetByIdAsync(configured.SessionId);
        if (session is null)
        {
            return;
        }

        HashSet<byte> raceLanes = configured.Lanes.Select(x => x.Lane).ToHashSet();
        HashSet<Guid> racePilots = configured.Lanes.Select(x => x.PilotId).ToHashSet();

        // A pilot can only be in one lane, so take race pilots out of any lane that isn't part of the race.
        foreach (OpenPracticeLane lane in session.Lanes.Where(x => !raceLanes.Contains(x.Lane) && x.PilotId.HasValue && racePilots.Contains(x.PilotId.Value)))
        {
            await _openPracticeCommandHandler.ResetLanePilot(configured.SessionId, lane.Lane);
        }

        foreach (OpenPracticeRaceLaneConfiguration lane in configured.Lanes)
        {
            await _openPracticeCommandHandler.EnableLane(configured.SessionId, lane.Lane);
            await _openPracticeCommandHandler.TuneLane(configured.SessionId, lane.Lane, lane.BandId, lane.FrequencyInMHz);
            await _openPracticeCommandHandler.SetLanePilot(configured.SessionId, lane.Lane, lane.PilotId);
        }
    }

    private async Task When(OpenPracticeRaceCountdownStarted started)
    {
        if (started.StartUtcTime <= DateTime.UtcNow)
        {
            return;
        }

        OpenPracticeRace? race = await _timingQueryHandler.GetRace(started.RaceId);
        OpenPracticeSession? session = await _timingQueryHandler.GetByIdAsync(started.SessionId);
        if (race is null || session is null || race.Status != OpenPracticeRaceStatus.CountingDown)
        {
            return;
        }

        List<RaceLaneDetails> lanes = race.Pilots
            .OrderBy(x => x.Lane)
            .Select(x => new RaceLaneDetails(x.Lane, x.PilotId, GetPilotName(x.PilotId), x.FrequencyInMHz, GetFrequencyName(x.BandId, x.FrequencyInMHz)))
            .ToList();

        await _eventChannel.PublishAsync(new RaceCountdownStarted(started.SessionId, Events.Integration.Models.SessionType.OpenPractice, session.TrackId, started.RaceId, race.LapCount, started.StartUtcTime, lanes));
    }

    private async Task When(OpenPracticeRaceFinished finished)
    {
        if (DateTime.UtcNow - finished.UtcTime > _staleAnnouncementAge)
        {
            return;
        }

        OpenPracticeRace? race = await _timingQueryHandler.GetRace(finished.RaceId);
        if (race is null)
        {
            return;
        }

        List<RaceResult> results = race.GetStandings()
            .Select((pilot, index) => new RaceResult(index + 1, pilot.PilotId, GetPilotName(pilot.PilotId), (uint)pilot.LapsCompleted, pilot.IsFinished, pilot.RaceTime))
            .ToList();

        await _eventChannel.PublishAsync(new RaceFinished(finished.SessionId, Events.Integration.Models.SessionType.OpenPractice, finished.RaceId, race.LapCount, results));
    }

    private async Task When(OpenPracticeRaceCancelled cancelled)
    {
        if (DateTime.UtcNow - cancelled.UtcTime > _staleAnnouncementAge)
        {
            return;
        }

        await _eventChannel.PublishAsync(new RaceCancelled(cancelled.SessionId, Events.Integration.Models.SessionType.OpenPractice, cancelled.RaceId));
    }

    private string? GetPilotName(Guid pilotId)
    {
        Pilot? pilot = _pilotProjection.GetPilotById(pilotId);
        return pilot?.Callsign ?? pilot?.Firstname ?? pilot?.Lastname;
    }

    private static string? GetFrequencyName(byte? bandId, int frequencyInMHz)
        => bandId.HasValue && Band.TryFindById(bandId.Value, frequencyInMHz, out BandFrequency frequency) ? frequency.Name : null;
}
