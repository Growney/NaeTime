namespace NaeTime.Online.Abstractions;

public interface IOnlineCommandHandler
{
    /// <summary>Starts signing this device in to NaeTime Online. The status returned has the code for the user to approve it with.</summary>
    Task<OnlineAccountStatus> Connect();
    /// <summary>Signs this device out of NaeTime Online. Linked sessions stop syncing until it's signed in again.</summary>
    Task Disconnect();
    /// <summary>Links a session on this device to a club session in NaeTime Online and starts syncing its timing.</summary>
    Task LinkSession(Guid sessionId, Guid onlineSessionId);
    Task UnlinkSession(Guid sessionId);
    /// <summary>Syncs the session's timing now rather than waiting for the next change.</summary>
    Task SyncSession(Guid sessionId);
}
