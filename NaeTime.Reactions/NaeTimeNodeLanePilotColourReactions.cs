using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Globalization;

namespace NaeTime.Reactions;

/// <summary>
/// Keeps each NaeTime node lane's pass colour set to the colour of the pilot flying that lane in the active session.
/// The node lane aggregate then maintains it across connection loss the same way it maintains frequencies.
/// </summary>
internal class NaeTimeNodeLanePilotColourReactions
{
    private readonly INaeTimeNodeCommandHandler _naeTimeNodeCommandHandler;
    private readonly IPilotQueryHandler _pilotQueryHandler;
    private readonly ITimingQueryHandler _openPracticeQueryHandler;
    private readonly ITrackQueryHandler _trackQueryHandler;
    private readonly ISessionQueryHandler _sessionQueryHandler;

    public NaeTimeNodeLanePilotColourReactions(INaeTimeNodeCommandHandler naeTimeNodeCommandHandler, IPilotQueryHandler pilotQueryHandler, ITimingQueryHandler openPracticeQueryHandler, ITrackQueryHandler trackQueryHandler, ISessionQueryHandler sessionQueryHandler)
    {
        _naeTimeNodeCommandHandler = naeTimeNodeCommandHandler ?? throw new ArgumentNullException(nameof(naeTimeNodeCommandHandler));
        _pilotQueryHandler = pilotQueryHandler ?? throw new ArgumentNullException(nameof(pilotQueryHandler));
        _openPracticeQueryHandler = openPracticeQueryHandler ?? throw new ArgumentNullException(nameof(openPracticeQueryHandler));
        _trackQueryHandler = trackQueryHandler ?? throw new ArgumentNullException(nameof(trackQueryHandler));
        _sessionQueryHandler = sessionQueryHandler ?? throw new ArgumentNullException(nameof(sessionQueryHandler));
    }

    private Task When(OpenPracticeSessionLanePilotSet set) => ApplyLanePilot(set.SessionId, set.Lane, set.PilotId);
    private Task When(OpenPracticeSessionLanePilotReset reset) => ApplyLanePilot(reset.SessionId, reset.Lane, null);
    private Task When(OpenPracticeSessionLanePilotSwapped swapped) => ApplyLanePilot(swapped.SessionId, swapped.Lane, swapped.PilotId);

    private async Task When(OpenPracticeSessionActivated activated)
    {
        OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(activated.SessionId);
        if (session is null)
        {
            return;
        }

        Track? track = await _trackQueryHandler.GetTrack(session.TrackId);
        if (track is null)
        {
            return;
        }

        foreach (OpenPracticeLane lane in session.Lanes)
        {
            uint colour = await GetPilotColour(lane.PilotId);
            await RequestPassColour(track, lane.Lane, colour);
        }
    }

    private async Task When(PilotColourChanged changed)
    {
        Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Type != SessionType.OpenPractice)
        {
            return;
        }

        OpenPracticeSession? session = await _openPracticeQueryHandler.GetByIdAsync(activeSession.Id);
        if (session is null)
        {
            return;
        }

        Track? track = await _trackQueryHandler.GetTrack(session.TrackId);
        if (track is null)
        {
            return;
        }

        uint colour = ParseColour(changed.Colour);
        foreach (OpenPracticeLane lane in session.Lanes.Where(x => x.PilotId == changed.PilotId))
        {
            await RequestPassColour(track, lane.Lane, colour);
        }
    }

    private async Task ApplyLanePilot(Guid sessionId, byte lane, Guid? pilotId)
    {
        Session? activeSession = await _sessionQueryHandler.GetActiveSession();
        if (activeSession is null || activeSession.Id != sessionId)
        {
            return;
        }

        Track? track = await _trackQueryHandler.GetTrack(activeSession.TrackId);
        if (track is null)
        {
            return;
        }

        uint colour = await GetPilotColour(pilotId);
        await RequestPassColour(track, lane, colour);
    }

    private async Task<uint> GetPilotColour(Guid? pilotId)
    {
        if (pilotId is null)
        {
            return 0;
        }

        Pilot? pilot = await _pilotQueryHandler.GetPilotById(pilotId.Value);
        return ParseColour(pilot?.Colour);
    }

    private async Task RequestPassColour(Track track, byte lane, uint colour)
    {
        foreach (Detector detector in track.Detectors)
        {
            if (lane >= detector.SupportedLanes || !detector.Type.HasFlag(DetectorType.NaeTime))
            {
                continue;
            }

            await _naeTimeNodeCommandHandler.RequestLanePassColour(detector.Id, lane, colour);
        }
    }

    /// <summary>
    /// Converts a pilot colour (#RGB, #RRGGBB or #RRGGBBAA) to 0xRRGGBB. Returns 0 (no flash) when the pilot has no usable colour.
    /// </summary>
    internal static uint ParseColour(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour))
        {
            return 0;
        }

        string hex = colour.Trim().TrimStart('#');
        if (hex.Length == 3)
        {
            hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
        }

        if (hex.Length < 6 || !uint.TryParse(hex.AsSpan(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return 0;
        }

        return rgb;
    }
}
