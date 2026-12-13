namespace NaeTime.Events.Domain;

/// <summary>
/// A session on this device was linked to a club session in NaeTime Online, so its timing is synced there.
/// </summary>
/// <param name="LinkId">Identifies this link online. A session linked again gets a new one, and the online results start over.</param>
/// <param name="ResultsUrl">Where the online results for the session are published.</param>
public record OnlineSessionLinked(Guid SessionId, Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, string ClubName, string ServerUrl, string ResultsUrl, DateTime LinkedUtc);

/// <summary>
/// A session on this device stopped syncing to NaeTime Online. What was already synced stays online.
/// </summary>
public record OnlineSessionUnlinked(Guid SessionId);
