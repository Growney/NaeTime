using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Sync;

namespace NaeTime.Online.Client;

public class OnlineQueryHandler(OnlineAuthenticationService authentication, OnlineApiClient api, OnlineDeviceIdentity device, OnlineSessionLinkProjection links,
    OnlineSyncService sync) : IOnlineQueryHandler
{
    public Task<OnlineAccountStatus> GetAccountStatus() => Task.FromResult(authentication.GetStatus());

    public async Task<IReadOnlyList<OnlineClub>> GetClubs()
        => authentication.IsConnected ? await api.GetClubs().ConfigureAwait(false) : [];

    public async Task<IReadOnlyList<OnlineClubSession>> GetOnlineSessions()
    {
        if (!authentication.IsConnected)
        {
            return [];
        }
        IReadOnlyList<OnlineScheduledSession> sessions = await api.GetSessions().ConfigureAwait(false);
        Guid deviceId = device.DeviceId;
        return sessions.Select(x =>
        {
            Guid? localSessionId = links.GetLinkToOnlineSession(x.Id)?.SessionId;
            string? timedElsewhereBy = localSessionId == null && x.TimedByDeviceId is Guid timedBy && timedBy != deviceId
                ? x.TimedByDeviceName ?? "another device"
                : null;
            return new OnlineClubSession(x.Id, x.ClubId, x.ClubName, x.Name, x.StartsUtc, x.Location, x.TrackName, localSessionId, timedElsewhereBy, x.SignedUpCount);
        }).ToList();
    }

    public Task<IReadOnlyList<OnlineSessionLinkDetails>> GetSessionLinks()
        => Task.FromResult<IReadOnlyList<OnlineSessionLinkDetails>>(links.GetLinks().Select(x => new OnlineSessionLinkDetails(x, sync.GetStatus(x.SessionId))).ToList());

    public Task<OnlineSessionLinkDetails?> GetSessionLink(Guid sessionId)
        => Task.FromResult(links.GetLink(sessionId) is OnlineSessionLink link ? new OnlineSessionLinkDetails(link, sync.GetStatus(sessionId)) : null);
}
