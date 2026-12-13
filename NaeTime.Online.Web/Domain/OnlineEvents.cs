namespace NaeTime.Online.Web.Domain;

/// <param name="Slug">The club's address on the site, e.g. /clubs/my-club.</param>
/// <param name="TimeZoneId">IANA time zone the club's sessions are shown in.</param>
public record ClubCreated(Guid ClubId, string Name, string Slug, string? Description, string TimeZoneId, string CreatedByUserId, string CreatedByUserName, DateTime CreatedUtc);
public record ClubDetailsChanged(Guid ClubId, string Name, string? Description, string TimeZoneId);
public record ClubOrganiserAdded(Guid ClubId, string UserId, string UserName);
public record ClubOrganiserRemoved(Guid ClubId, string UserId);

/// <summary>A session was scheduled in the club: on the site, or by a NaeTime client publishing a session it created.</summary>
public record ClubSessionScheduled(Guid SessionId, Guid ClubId, string Name, DateTime StartsUtc, string? Location, string? Description);
public record ClubSessionDetailsChanged(Guid SessionId, string Name, DateTime StartsUtc, string? Location, string? Description);
public record ClubSessionCancelled(Guid SessionId);

/// <summary>
/// A NaeTime client started timing the club session, so its timing is synced against the link. Only that device can time it until
/// it's released; when the same device starts it again with another of its sessions, the results start over from that session.
/// </summary>
/// <param name="DeviceId">The device timing it; null for links made before devices were identified.</param>
/// <param name="TrackId">The device's track the session is flown on, if it said; the synced session's details say from then on.</param>
/// <param name="TrackName">The track's name, if it said.</param>
public record ClubSessionLinked(Guid SessionId, Guid LinkId, Guid ClientSessionId, string ClientSessionName, string? DeviceName, string LinkedByUserId, DateTime LinkedUtc,
    Guid? DeviceId = null, Guid? TrackId = null, string? TrackName = null);
/// <summary>The session was released from the device timing it, so another can start it. Its results go with the link.</summary>
public record ClubSessionUnlinked(Guid SessionId, Guid LinkId);
