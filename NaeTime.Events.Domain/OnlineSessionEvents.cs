namespace NaeTime.Events.Domain;

/// <summary>
/// A session on this device started timing a club session in NaeTime Online: it was published to a club, or a session scheduled online
/// was started here. Its timing is synced there.
/// </summary>
/// <param name="LinkId">Identifies this device's timing of the session online. Each time it's started again it gets a new one.</param>
/// <param name="ResultsUrl">Where the online results for the session are published.</param>
/// <param name="ClubId">The club the session is in; null for sessions linked before it was recorded.</param>
public record OnlineSessionLinked(Guid SessionId, Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, string ClubName, string ServerUrl, string ResultsUrl, DateTime LinkedUtc, Guid? ClubId = null);

/// <summary>
/// A session on this device stopped syncing to NaeTime Online. What was already synced stays online.
/// </summary>
public record OnlineSessionUnlinked(Guid SessionId);

/// <summary>
/// Pilots who signed up for the online session were brought into the session on this device: matched to a pilot here by email, or
/// created. Each is only brought in once, so a pilot the marshal takes out of the session stays out.
/// </summary>
/// <param name="OnlinePilotIds">The pilots, by their id in NaeTime Online.</param>
public record OnlineSessionPilotsImported(Guid SessionId, IReadOnlyList<Guid> OnlinePilotIds);
