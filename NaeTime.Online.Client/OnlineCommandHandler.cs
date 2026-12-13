using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using Microsoft.Extensions.Logging;
using NaeTime.Online.Client.Links;
using NaeTime.Online.Client.Pilots;
using NaeTime.Online.Client.Sync;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Online.Client;

public class OnlineCommandHandler(OnlineAuthenticationService authentication, OnlineApiClient api, OnlineDeviceIdentity device, IAggregateRepository repository,
    OnlineSessionLinkProjection links, OnlineSyncService sync, ITimingQueryHandler timing, ITrackQueryHandler tracks, IOpenPracticeCommandHandler openPractice,
    ISessionsCommandHandler sessions, OnlinePilotImporter importer, ILogger<OnlineCommandHandler> logger) : IOnlineCommandHandler
{
    public Task<OnlineAccountStatus> Connect() => authentication.StartDeviceAuthorization();

    public Task Disconnect()
    {
        authentication.SignOut();
        return Task.CompletedTask;
    }

    public async Task PublishSession(Guid sessionId, Guid clubId)
    {
        OpenPracticeSession session = await timing.GetByIdAsync(sessionId).ConfigureAwait(false)
            ?? throw new ArgumentException("Only open practice sessions can be published to NaeTime Online.", nameof(sessionId));
        if (links.GetLink(sessionId) is OnlineSessionLink link)
        {
            if (link.ClubId != null && link.ClubId != clubId)
            {
                throw new InvalidOperationException($"This session is already published to {link.ClubName}.");
            }
        }
        Track? track = await tracks.GetTrack(session.TrackId).ConfigureAwait(false);

        // The club session gets this session's id, so publishing it again (such as when the response was lost) changes nothing.
        SessionTimingResponse timed = await api.PublishSession(clubId,
            new PublishSessionRequest(sessionId, session.Name, session.TrackId, track?.Name, device.DeviceId, device.DeviceName)).ConfigureAwait(false);
        await RecordLink(sessionId, timed).ConfigureAwait(false);
    }

    public async Task StartOnlineSession(Guid onlineSessionId, Guid trackId)
    {
        // The session here gets the online session's id, so starting it again (such as after it failed part way, or stopped syncing)
        // carries on with the same session.
        Guid sessionId = onlineSessionId;
        OpenPracticeSession? session = await timing.GetByIdAsync(sessionId).ConfigureAwait(false);
        Guid sessionTrackId = session?.TrackId ?? trackId;
        Track track = await tracks.GetTrack(sessionTrackId).ConfigureAwait(false)
            ?? throw new ArgumentException("That track doesn't exist on this device.", nameof(trackId));

        // Claimed online first, so nothing is created here when another device is timing it.
        SessionTimingResponse timed = await api.StartSession(onlineSessionId,
            new StartSessionRequest(sessionId, track.Id, track.Name, device.DeviceId, device.DeviceName)).ConfigureAwait(false);
        if (session == null)
        {
            await openPractice.ScheduleSession(sessionId, track.Id, timed.OnlineSessionName, null, null).ConfigureAwait(false);
        }
        await RecordLink(sessionId, timed).ConfigureAwait(false);
        await sessions.ActivateOpenPracticeSession(sessionId).ConfigureAwait(false);

        try
        {
            await importer.Import(sessionId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException)
        {
            // The session is started either way; the sign ups come in with the next import.
            logger.LogWarning(ex, "Couldn't bring the pilots who signed up in NaeTime Online into session {SessionId}", sessionId);
        }
    }

    public Task<OnlinePilotImport> ImportSignedUpPilots(Guid sessionId) => importer.Import(sessionId);

    private async Task RecordLink(Guid sessionId, SessionTimingResponse timed)
    {
        await ConcurrencyException.Retry(async () =>
        {
            SessionOnlineLink link = await repository.Get<SessionOnlineLink, Guid>(sessionId).ConfigureAwait(false) ?? repository.CreateNew<SessionOnlineLink>();
            link.Link(sessionId, timed.OnlineSessionId, timed.LinkId, timed.OnlineSessionName, timed.ClubId, timed.ClubName, authentication.ServerUrl, timed.ResultsUrl);
            await repository.Save<SessionOnlineLink, Guid>(link).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await links.WaitFor(sessionId, x => x?.LinkId == timed.LinkId).ConfigureAwait(false);
        sync.RequestSync(sessionId);
    }

    public async Task StopSyncing(Guid sessionId)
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
