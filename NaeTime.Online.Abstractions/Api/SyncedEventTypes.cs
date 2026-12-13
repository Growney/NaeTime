using NaeTime.Events.Integration;

namespace NaeTime.Online.Abstractions.Api;

/// <summary>
/// The integration events a device syncs to NaeTime Online for a session it's timing: what NaeTime Online needs to show the session's
/// results, and its track's. NaeTime Online accepts no others.
/// </summary>
public static class SyncedEventTypes
{
    public static readonly IReadOnlyList<Type> All =
    [
        typeof(SessionDetailsChanged),
        typeof(SessionActivated),
        typeof(SessionDeactivated),
        typeof(SessionLaneChanged),
        typeof(SessionPilotAttended),
        typeof(SessionPilotLeft),
        typeof(PilotDetailsChanged),
        typeof(PilotDetectionRecorded),
        typeof(PilotDetectionChanged),
        typeof(PilotDetectionRemoved),
        typeof(PilotLapRecorded),
        typeof(PilotLapChanged),
        typeof(PilotLapRemoved),
        typeof(PilotTimingMomentsChanged),
        typeof(PilotsMostRecentDetectionChanged),
        typeof(PilotsMostRecentDetectionCleared),
        typeof(RaceChanged),
        typeof(TrackDetailsChanged),
    ];

    private static readonly Dictionary<string, Type> _byName = All.ToDictionary(x => x.Name);

    public static string GetName(Type type) => type.Name;

    public static Type? Find(string name) => _byName.TryGetValue(name, out Type? type) ? type : null;
}
