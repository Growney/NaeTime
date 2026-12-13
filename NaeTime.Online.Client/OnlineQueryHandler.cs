using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Sync;

namespace NaeTime.Online.Client;

public class OnlineQueryHandler(OnlineAuthenticationService authentication, OnlineApiClient api, OnlineSessionLinkProjection links, OnlineSyncService sync) : IOnlineQueryHandler
{
    public Task<OnlineAccountStatus> GetAccountStatus() => Task.FromResult(authentication.GetStatus());

    public async Task<IReadOnlyList<OnlineClubSession>> GetOnlineSessions()
    {
        if (!authentication.IsConnected)
        {
            return [];
        }
        IReadOnlyList<OnlineLinkableSession> sessions = await api.GetLinkableSessions().ConfigureAwait(false);
        return sessions.Select(x => new OnlineClubSession(x.Id, x.ClubId, x.ClubName, x.Name, x.StartsUtc, x.Location, x.LinkedClientSessionId, x.LinkedClientSessionName, x.LinkedDeviceName)).ToList();
    }

    public Task<IReadOnlyList<OnlineSessionLinkDetails>> GetSessionLinks()
        => Task.FromResult<IReadOnlyList<OnlineSessionLinkDetails>>(links.GetLinks().Select(x => new OnlineSessionLinkDetails(x, sync.GetStatus(x.SessionId))).ToList());

    public Task<OnlineSessionLinkDetails?> GetSessionLink(Guid sessionId)
        => Task.FromResult(links.GetLink(sessionId) is OnlineSessionLink link ? new OnlineSessionLinkDetails(link, sync.GetStatus(sessionId)) : null);
}
