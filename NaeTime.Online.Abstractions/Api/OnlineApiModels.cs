using System.Text.Json;

namespace NaeTime.Online.Abstractions.Api;

/// <summary>The signed in NaeTime Online user.</summary>
public record OnlineUser(string Id, string UserName);

/// <summary>A club session in a club the signed in user organises, that a NaeTime client can start and time.</summary>
/// <param name="TimedByDeviceId">The device timing it, once one has started it. Only that device can publish to it.</param>
/// <param name="TimedByDeviceName">How the device timing it is named, if it gave a name.</param>
/// <param name="SignedUpCount">How many pilots have signed up to fly it.</param>
public record OnlineScheduledSession(Guid Id, Guid ClubId, string ClubName, string Name, DateTime StartsUtc, string? Location, Guid? TrackId, string? TrackName,
    Guid? TimedByDeviceId, string? TimedByDeviceName, int SignedUpCount = 0);

/// <summary>
/// A pilot signed up for a club session, for the device timing it to add to its session. The device matches them to its own pilots by
/// <paramref name="PilotId"/>, or else by email address, and creates a pilot with these details for one it doesn't have. From then on
/// only the id is synced.
/// </summary>
/// <param name="PilotId">The pilot in NaeTime Online.</param>
/// <param name="Email">The pilot's verified email address, normalised (trimmed, lower case), only for matching.</param>
public record OnlineSessionPilot(Guid PilotId, string Email, string? Firstname, string? Lastname, string Callsign, string? Colour);

/// <summary>
/// Asks which NaeTime Online pilots have these (normalised) email addresses, so the device can match its pilots to them and sync their
/// ids instead. NaeTime Online doesn't keep the addresses it's asked about.
/// </summary>
public record ResolvePilotsRequest(IReadOnlyList<string> Emails)
{
    /// <summary>The most addresses in one request.</summary>
    public const int MaxEmails = 200;
}

/// <summary>A NaeTime Online pilot with a verified email address the device asked about.</summary>
public record OnlinePilotMatch(string Email, Guid PilotId);

/// <summary>
/// Publishes a session created on a NaeTime client to one of the user's clubs: NaeTime Online creates a club session for it, with the
/// client session's id, timed by the device that sent it. Sending it again changes nothing, so it can be retried.
/// </summary>
/// <param name="DeviceId">Identifies the device, which is the only one that can publish to the session.</param>
public record PublishSessionRequest(Guid ClientSessionId, string Name, Guid TrackId, string? TrackName, Guid DeviceId, string? DeviceName);

/// <summary>
/// Starts timing a club session on a NaeTime client, on one of the device's tracks. Refused (409) when another device is timing it.
/// The device that's timing it can start it again, such as with another of its sessions, which starts the results over.
/// </summary>
public record StartSessionRequest(Guid ClientSessionId, Guid TrackId, string? TrackName, Guid DeviceId, string? DeviceName);

/// <summary>The club session a NaeTime client session is timing.</summary>
/// <param name="LinkId">Identifies this device's timing of the session. Timing is uploaded against it.</param>
/// <param name="ResultsUrl">Absolute URL of the session's public results.</param>
public record SessionTimingResponse(Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, Guid ClubId, string ClubName, string ResultsUrl);

/// <summary>The state of a link's sync, which also tells the device the link still exists.</summary>
/// <param name="LastSyncUtc">When NaeTime Online last received timing for the link; null until it has.</param>
public record LinkSyncState(Guid LinkId, DateTime? LastSyncUtc);

/// <summary>One of the device's integration events about a timed session, in the order the device recorded it.</summary>
/// <param name="Type">The event's type name: one of <see cref="SyncedEventTypes"/>.</param>
/// <param name="Data">The event, serialised with the web defaults.</param>
public record SyncedEvent(string Type, JsonElement Data);

/// <summary>
/// A batch of a timed session's integration events.
/// <para>
/// The device syncs a link in epochs. Each starts with a snapshot: the events that describe the session as it is now, as if each part
/// had just been recorded. The changes that follow are numbered on from it, one sequence number per event, so NaeTime Online applies
/// each exactly once: a batch it already has is ignored, so one whose response was lost can be sent again, and one that leaves a gap is
/// refused as out of step (409), which has the device start a new epoch with a new snapshot. The device does that whenever it can't be
/// sure it has every change, such as when it starts up.
/// </para>
/// </summary>
/// <param name="Epoch">The epoch the events belong to; new for each snapshot.</param>
/// <param name="FirstSequence">The sequence number of the first event in the batch; the others follow on from it. 0 for a snapshot.</param>
/// <param name="IsSnapshot">
/// The events are the epoch's snapshot, sent whole in one batch. NaeTime Online makes what it has match it, recording only what's
/// different, so the results people are looking at don't empty and refill.
/// </param>
public record SyncedEventBatch(Guid Epoch, long FirstSequence, bool IsSnapshot, IReadOnlyList<SyncedEvent> Events)
{
    /// <summary>The most events in a batch of changes.</summary>
    public const int MaxEvents = 5000;

    /// <summary>The most events in a snapshot.</summary>
    public const int MaxSnapshotEvents = 200_000;
}

public static class OnlineApiRoutes
{
    public const string Me = "api/me";
    /// <summary>The clubs the user organises, which sessions can be published to.</summary>
    public const string Clubs = "api/clubs";
    /// <summary>The upcoming and recent sessions of the clubs the user organises.</summary>
    public const string Sessions = "api/sessions";
    public static string PublishSession(Guid clubId) => $"api/clubs/{clubId}/sessions";
    public static string StartSession(Guid onlineSessionId) => $"api/sessions/{onlineSessionId}/start";
    /// <summary>The pilots signed up for a session in a club the user organises.</summary>
    public static string SessionPilots(Guid onlineSessionId) => $"api/sessions/{onlineSessionId}/pilots";
    /// <summary>Matches email addresses to pilots, so devices sync pilot ids rather than emails.</summary>
    public const string ResolvePilots = "api/pilots/resolve";
    public static string SyncState(Guid linkId) => $"api/links/{linkId}/sync";
    public static string Events(Guid linkId) => $"api/links/{linkId}/events";
}
