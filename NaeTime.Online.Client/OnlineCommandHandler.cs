using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using Microsoft.Extensions.Options;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Sync;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;

namespace NaeTime.Online.Client;

public class OnlineCommandHandler(OnlineAuthenticationService authentication, OnlineApiClient api, IAggregateRepository repository, OnlineSessionLinkProjection links,
    OnlineSyncService sync, IOpenPracticeProjection openPracticeProjection, IOptions<NaeTimeOnlineOptions> options) : IOnlineCommandHandler
{
    public Task<OnlineAccountStatus> Connect() => authentication.StartDeviceAuthorization();

    public Task Disconnect()
    {
        authentication.SignOut();
        return Task.CompletedTask;
    }

    public async Task LinkSession(Guid sessionId, Guid onlineSessionId)
    {
        OpenPracticeSession session = openPracticeProjection.GetSession(sessionId) ?? throw new ArgumentException("Only open practice sessions can be linked to NaeTime Online.", nameof(sessionId));
        string deviceName = string.IsNullOrWhiteSpace(options.Value.DeviceName) ? Environment.MachineName : options.Value.DeviceName;

        LinkSessionResponse linked = await api.LinkSession(onlineSessionId, new LinkSessionRequest(sessionId, session.Name, deviceName)).ConfigureAwait(false);

        await ConcurrencyException.Retry(async () =>
        {
            SessionOnlineLink link = await repository.Get<SessionOnlineLink, Guid>(sessionId).ConfigureAwait(false) ?? repository.CreateNew<SessionOnlineLink>();
            link.Link(sessionId, linked.OnlineSessionId, linked.LinkId, linked.OnlineSessionName, linked.ClubName, authentication.ServerUrl, linked.ResultsUrl);
            await repository.Save<SessionOnlineLink, Guid>(link).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await links.WaitFor(sessionId, x => x?.LinkId == linked.LinkId).ConfigureAwait(false);
        sync.RequestSync(sessionId);
    }

    public async Task UnlinkSession(Guid sessionId)
    {
        await ConcurrencyException.Retry(async () =>
        {
            SessionOnlineLink? link = await repository.Get<SessionOnlineLink, Guid>(sessionId).ConfigureAwait(false);
            if (link == null)
            {
                return;
            }
            link.Unlink();
            await repository.Save<SessionOnlineLink, Guid>(link).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await links.WaitFor(sessionId, x => x == null).ConfigureAwait(false);
    }

    public Task SyncSession(Guid sessionId)
    {
        sync.RequestSync(sessionId);
        return Task.CompletedTask;
    }
}
