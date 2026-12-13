namespace NaeTime.Online.Web.Domain;

/// <param name="Slug">The club's address on the site, e.g. /clubs/my-club.</param>
/// <param name="TimeZoneId">IANA time zone the club's sessions are shown in.</param>
public record ClubCreated(Guid ClubId, string Name, string Slug, string? Description, string TimeZoneId, string CreatedByUserId, string CreatedByUserName, DateTime CreatedUtc);
public record ClubDetailsChanged(Guid ClubId, string Name, string? Description, string TimeZoneId);
public record ClubOrganiserAdded(Guid ClubId, string UserId, string UserName);
public record ClubOrganiserRemoved(Guid ClubId, string UserId);

public record ClubSessionScheduled(Guid SessionId, Guid ClubId, string Name, DateTime StartsUtc, string? Location, string? Description);
public record ClubSessionDetailsChanged(Guid SessionId, string Name, DateTime StartsUtc, string? Location, string? Description);
public record ClubSessionCancelled(Guid SessionId);

/// <summary>
/// A NaeTime client session was linked to the club session, so its timing is synced against the link. Linking another
/// client session replaces the link, and the results start over from that session's timing.
/// </summary>
public record ClubSessionLinked(Guid SessionId, Guid LinkId, Guid ClientSessionId, string ClientSessionName, string? DeviceName, string LinkedByUserId, DateTime LinkedUtc);
public record ClubSessionUnlinked(Guid SessionId, Guid LinkId);
