namespace NaeTime.Online.Abstractions;

public interface IOnlineQueryHandler
{
    Task<OnlineAccountStatus> GetAccountStatus();
    /// <summary>The club sessions the signed in user organises, to link a session to. Empty when not signed in.</summary>
    Task<IReadOnlyList<OnlineClubSession>> GetOnlineSessions();
    Task<IReadOnlyList<OnlineSessionLinkDetails>> GetSessionLinks();
    Task<OnlineSessionLinkDetails?> GetSessionLink(Guid sessionId);
}
