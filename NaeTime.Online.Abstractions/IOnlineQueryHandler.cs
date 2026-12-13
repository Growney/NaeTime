namespace NaeTime.Online.Abstractions;

public interface IOnlineQueryHandler
{
    Task<OnlineAccountStatus> GetAccountStatus();
    /// <summary>The clubs the signed in user organises, to publish sessions to. Empty when not signed in.</summary>
    Task<IReadOnlyList<OnlineClub>> GetClubs();
    /// <summary>The upcoming and recent sessions of the clubs the signed in user organises. Empty when not signed in.</summary>
    Task<IReadOnlyList<OnlineClubSession>> GetOnlineSessions();
    /// <summary>The sessions on this device that are published to NaeTime Online.</summary>
    Task<IReadOnlyList<OnlineSessionLinkDetails>> GetSessionLinks();
    Task<OnlineSessionLinkDetails?> GetSessionLink(Guid sessionId);
}
