namespace NaeTime.Online.Abstractions;

public interface IOnlineCommandHandler
{
    /// <summary>Starts signing this device in to NaeTime Online. The status returned has the code for the user to approve it with.</summary>
    Task<OnlineAccountStatus> Connect();
    /// <summary>Signs this device out of NaeTime Online. Published sessions stop syncing until it's signed in again.</summary>
    Task Disconnect();
    /// <summary>
    /// Publishes a session on this device to one of the user's clubs in NaeTime Online, which creates a club session for it with the
    /// session's details, and starts syncing its timing there.
    /// </summary>
    Task PublishSession(Guid sessionId, Guid clubId);
    /// <summary>
    /// Starts a session scheduled in NaeTime Online on this device, on one of its tracks: creates the session here (with the online
    /// session's id and name), makes it the active session and starts syncing its timing. Refused when another device is timing it.
    /// </summary>
    Task StartOnlineSession(Guid onlineSessionId, Guid trackId);
    /// <summary>Stops syncing the session to NaeTime Online. What was already synced stays online.</summary>
    Task StopSyncing(Guid sessionId);
    /// <summary>Syncs the session's timing now rather than waiting for the next change.</summary>
    Task SyncSession(Guid sessionId);
    /// <summary>
    /// Brings the pilots who've signed up for the session in NaeTime Online into it here: each is matched to a pilot here by email
    /// address, or created, and added to the session. Pilots already brought in aren't again. Starting an online session does this too.
    /// </summary>
    Task<OnlinePilotImport> ImportSignedUpPilots(Guid sessionId);
}
