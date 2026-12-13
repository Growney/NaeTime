namespace NaeTime.Online.Abstractions;

public enum OnlineConnectionState
{
    /// <summary>Not signed in to NaeTime Online.</summary>
    Disconnected,
    /// <summary>Waiting for the user to approve this device with <see cref="OnlineAccountStatus.UserCode"/>.</summary>
    AwaitingApproval,
    Connected,
}

/// <summary>Whether this device is signed in to NaeTime Online.</summary>
/// <param name="UserCode">While approval is awaited, the code the user enters at <paramref name="VerificationUri"/>.</param>
/// <param name="VerificationUriComplete">The verification page with the code filled in, for a link or QR code.</param>
/// <param name="Error">Why the last attempt to sign in failed, if it did.</param>
public record OnlineAccountStatus(string ServerUrl, OnlineConnectionState State, string? UserName, string? UserCode, string? VerificationUri, string? VerificationUriComplete, DateTime? CodeExpiresUtc, string? Error);

/// <summary>A club in NaeTime Online the signed in user organises, which sessions on this device can be published to.</summary>
public record OnlineClub(Guid Id, string Name);

/// <summary>A session scheduled in NaeTime Online, in a club the signed in user organises.</summary>
/// <param name="LocalSessionId">The session on this device that's timing it, if there is one.</param>
/// <param name="TimedElsewhereBy">
/// When another device is timing it, how that device is named. Only that device can publish to it, so it can't be started here.
/// </param>
/// <param name="SignedUpCount">How many pilots have signed up to fly it. They're added to the session here when it's started.</param>
public record OnlineClubSession(Guid Id, Guid ClubId, string ClubName, string Name, DateTime StartsUtc, string? Location, string? TrackName, Guid? LocalSessionId, string? TimedElsewhereBy,
    int SignedUpCount = 0)
{
    /// <summary>It can be started on this device.</summary>
    public bool CanStart => LocalSessionId == null && TimedElsewhereBy == null;
}

/// <summary>A session on this device that's published to a club session in NaeTime Online, so its timing syncs there.</summary>
/// <param name="ClubId">The club it's published to; null for sessions linked before it was recorded.</param>
public record OnlineSessionLink(Guid SessionId, Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, string ClubName, string ServerUrl, string ResultsUrl, DateTime LinkedUtc, Guid? ClubId);

/// <param name="Uploads">Changes uploaded to NaeTime Online since this device started.</param>
/// <param name="Error">Why the last sync failed, if it did. Syncing is retried.</param>
public record OnlineSyncStatus(bool IsSyncing, DateTime? LastSyncUtc, long Uploads, string? Error);

public record OnlineSessionLinkDetails(OnlineSessionLink Link, OnlineSyncStatus Sync);

/// <summary>What bringing a session's online sign ups into it here did.</summary>
/// <param name="SignedUp">Pilots signed up for it online.</param>
/// <param name="Created">Pilots created here, as none here had their email address.</param>
/// <param name="Added">Pilots added to the session here.</param>
public record OnlinePilotImport(int SignedUp, int Created, int Added);
