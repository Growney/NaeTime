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

/// <summary>A club session in NaeTime Online that a session on this device can be linked to.</summary>
public record OnlineClubSession(Guid Id, Guid ClubId, string ClubName, string Name, DateTime StartsUtc, string? Location, Guid? LinkedClientSessionId, string? LinkedClientSessionName, string? LinkedDeviceName);

/// <summary>A session on this device that syncs to a club session in NaeTime Online.</summary>
public record OnlineSessionLink(Guid SessionId, Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, string ClubName, string ServerUrl, string ResultsUrl, DateTime LinkedUtc);

/// <param name="Uploads">Changes uploaded to NaeTime Online since this device started.</param>
/// <param name="Error">Why the last sync failed, if it did. Syncing is retried.</param>
public record OnlineSyncStatus(bool IsSyncing, DateTime? LastSyncUtc, long Uploads, string? Error);

public record OnlineSessionLinkDetails(OnlineSessionLink Link, OnlineSyncStatus Sync);
