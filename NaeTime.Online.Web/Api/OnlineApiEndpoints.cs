using Microsoft.AspNetCore.Http.Metadata;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Web.Domain;
using NaeTime.Online.Web.Identity;
using NaeTime.Online.Web.Services;
using NaeTime.Query.Abstractions.Models;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using System.Security.Claims;

namespace NaeTime.Online.Web.Api;

/// <summary>The API NaeTime clients call with the access token they got by signing in with the device flow.</summary>
public static class OnlineApiEndpoints
{
    public const string ClientPolicy = "NaeTimeClient";

    public static IServiceCollection AddOnlineApi(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder().AddPolicy(ClientPolicy, policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(OnlineConstants.SyncScope)));
        return services;
    }

    public static void MapOnlineApi(this WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/").RequireAuthorization(ClientPolicy).DisableAntiforgery();

        api.MapGet(OnlineApiRoutes.Me, (ClaimsPrincipal user) => Results.Ok(new OnlineUser(user.GetUserId()!, user.GetUserName())));

        api.MapGet(OnlineApiRoutes.Clubs, (ClaimsPrincipal user, ClubDirectoryProjection directory)
            => Results.Ok(directory.GetClubsOrganisedBy(user.GetUserId()!).Select(x => new OnlineClub(x.Id, x.Name)).ToList()));

        // Sessions in clubs the user organises, from a couple of days ago on, soonest first.
        api.MapGet(OnlineApiRoutes.Sessions, (ClaimsPrincipal user, ClubDirectoryProjection directory) =>
        {
            string userId = user.GetUserId()!;
            DateTime from = DateTime.UtcNow.AddDays(-2);
            List<OnlineScheduledSession> sessions = directory.GetClubsOrganisedBy(userId)
                .SelectMany(club => directory.GetSessions(club.Id).Where(x => !x.IsCancelled && x.StartsUtc >= from).Select(session => (club, session)))
                .OrderBy(x => x.session.StartsUtc)
                .Select(x => new OnlineScheduledSession(x.session.Id, x.club.Id, x.club.Name, x.session.Name, x.session.StartsUtc, x.session.Location,
                    x.session.TrackId, directory.GetTrack(x.session)?.Name, x.session.Link?.DeviceId, x.session.Link?.DeviceName, x.session.SignedUpPilots.Count))
                .ToList();
            return Results.Ok(sessions);
        });

        // The pilots signed up for a session, for the device timing it to match to its own pilots by email (it syncs their ids). Only the
        // club's organisers get them, and only pilots whose addresses are verified, as only those can be matched.
        api.MapGet("api/sessions/{sessionId:guid}/pilots", async (Guid sessionId, ClaimsPrincipal user, ClubDirectoryProjection directory, PilotDirectoryProjection pilots,
            PilotService pilotService) =>
        {
            if (directory.GetSession(sessionId) is not ClubSessionView session || directory.GetClub(session.ClubId) is not ClubView club)
            {
                return Results.NotFound();
            }
            if (!club.IsOrganiser(user.GetUserId()))
            {
                return Forbidden();
            }
            List<OnlineSessionPilot> signedUp = [];
            foreach (PilotView pilot in session.SignedUpPilots.Select(pilots.GetPilot).OfType<PilotView>().Where(x => x.IsComplete))
            {
                if (await pilotService.IsEmailVerified(pilot))
                {
                    signedUp.Add(new OnlineSessionPilot(pilot.Id, pilot.Email, pilot.Firstname, pilot.Lastname, pilot.Callsign!, pilot.Colour));
                }
            }
            return Results.Ok(signedUp);
        });

        // Which pilots have the email addresses a device's pilots have, so it can sync their ids rather than their addresses. Only
        // verified addresses match. The addresses asked about aren't kept.
        api.MapPost(OnlineApiRoutes.ResolvePilots, async (ResolvePilotsRequest request, PilotDirectoryProjection pilots, PilotService pilotService) =>
        {
            if (request.Emails == null || request.Emails.Count > ResolvePilotsRequest.MaxEmails)
            {
                return Results.BadRequest($"Ask about 1 to {ResolvePilotsRequest.MaxEmails} email addresses at a time.");
            }
            List<OnlinePilotMatch> matches = [];
            foreach (string email in request.Emails.Select(PilotEmail.TryNormalise).OfType<string>().Distinct())
            {
                if (pilots.GetPilotByEmail(email) is PilotView pilot && await pilotService.IsEmailVerified(pilot))
                {
                    matches.Add(new OnlinePilotMatch(email, pilot.Id));
                }
            }
            return Results.Ok(matches);
        });

        // A session the device created, published to one of the user's clubs. The club session gets the client session's id.
        api.MapPost("api/clubs/{clubId:guid}/sessions", async (Guid clubId, PublishSessionRequest request, ClaimsPrincipal user, HttpContext context,
            ClubDirectoryProjection directory, ClubService clubs, IConfiguration configuration) =>
        {
            if (directory.GetClub(clubId) is not ClubView club)
            {
                return Results.NotFound();
            }
            if (!club.IsOrganiser(user.GetUserId()))
            {
                return Forbidden();
            }
            if (request.ClientSessionId == Guid.Empty || request.TrackId == Guid.Empty || request.DeviceId == Guid.Empty)
            {
                return Results.BadRequest("The session, its track and the device are needed.");
            }
            return await StartTiming(context, configuration, directory, request.ClientSessionId, () => clubs.PublishSession(clubId, request.ClientSessionId, request.Name,
                request.TrackId, request.TrackName, request.DeviceId, request.DeviceName, user.GetUserId()!));
        });

        // A session scheduled here, started on the device. Refused while another device is timing it.
        api.MapPost("api/sessions/{sessionId:guid}/start", async (Guid sessionId, StartSessionRequest request, ClaimsPrincipal user, HttpContext context,
            ClubDirectoryProjection directory, ClubService clubs, IConfiguration configuration) =>
        {
            if (directory.GetSession(sessionId) is not ClubSessionView session || directory.GetClub(session.ClubId) is not ClubView club)
            {
                return Results.NotFound();
            }
            if (!club.IsOrganiser(user.GetUserId()))
            {
                return Forbidden();
            }
            if (request.ClientSessionId == Guid.Empty || request.TrackId == Guid.Empty || request.DeviceId == Guid.Empty)
            {
                return Results.BadRequest("The session, its track and the device are needed.");
            }
            return await StartTiming(context, configuration, directory, sessionId, () => clubs.StartSession(sessionId, request.ClientSessionId,
                request.TrackId, request.TrackName, request.DeviceId, request.DeviceName, user.GetUserId()!));
        });

        api.MapGet("api/links/{linkId:guid}/sync", (Guid linkId, ClaimsPrincipal user, ClubDirectoryProjection directory) =>
            Authorise(linkId, user, directory, out SessionLinkView? link) ?? Results.Ok(new LinkSyncState(linkId, link!.LastSyncUtc)));

        // The link's integration events, numbered in order. A 409 means they don't follow on from what's here, so the device sends a new
        // snapshot. A snapshot is the whole session in one upload, so it's allowed more than the server's usual limit once decompressed.
        api.MapPost("api/links/{linkId:guid}/events", (Guid linkId, SyncedEventBatch batch, ClaimsPrincipal user, ClubDirectoryProjection directory, LinkedTimingSyncService sync)
            => Apply(linkId, user, directory, link => sync.Apply(link, batch)))
            .WithMetadata(new RequestSizeLimit(128L * 1024 * 1024));
    }

    private sealed class RequestSizeLimit(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize { get; } = maxRequestBodySize;
    }

    /// <summary>Starts the device timing a club session, answering with what it's now timing; a 409 when another device is timing it.</summary>
    private static async Task<IResult> StartTiming(HttpContext context, IConfiguration configuration, ClubDirectoryProjection directory, Guid sessionId, Func<Task<Guid>> start)
    {
        Guid linkId;
        try
        {
            linkId = await start();
        }
        catch (SessionTimedElsewhereException ex)
        {
            return Results.Conflict(ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(ex is ArgumentException { ParamName: string name } ? ex.Message.Replace($" (Parameter '{name}')", string.Empty) : ex.Message);
        }

        ClubSessionView session = directory.GetSession(sessionId) ?? throw new InvalidOperationException("The session wasn't saved.");
        ClubView club = directory.GetClub(session.ClubId) ?? throw new InvalidOperationException("The session's club doesn't exist.");
        string resultsUrl = $"{PublicUrl(context, configuration)}/sessions/{session.Id}/results";
        return Results.Ok(new SessionTimingResponse(session.Id, linkId, session.Name, club.Id, club.Name, resultsUrl));
    }

    /// <summary>Applies an upload to the link, if the user may sync to it.</summary>
    private static async Task<IResult> Apply(Guid linkId, ClaimsPrincipal user, ClubDirectoryProjection directory, Func<SessionLinkView, Task> apply)
    {
        if (Authorise(linkId, user, directory, out SessionLinkView? link) is IResult refused)
        {
            return refused;
        }
        try
        {
            await apply(link!);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(ex.Message);
        }
        catch (LinkOutOfStepException ex)
        {
            return Results.Conflict(ex.Message);
        }
        return Results.NoContent();
    }

    /// <summary>Refuses unless the link is the current link of a session in a club the user organises.</summary>
    private static IResult? Authorise(Guid linkId, ClaimsPrincipal user, ClubDirectoryProjection directory, out SessionLinkView? link)
    {
        link = null;
        if (directory.GetSessionByLink(linkId) is not ClubSessionView session || directory.GetClub(session.ClubId) is not ClubView club)
        {
            return Results.NotFound();
        }
        if (!club.IsOrganiser(user.GetUserId()))
        {
            return Forbidden();
        }
        link = session.Link;
        return null;
    }

    /// <summary>A 403 for the client, not the cookie scheme's redirect to the site's access denied page.</summary>
    private static IResult Forbidden() => Results.Forbid(authenticationSchemes: [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme]);

    /// <summary>The site's public address: <c>PublicUrl</c> from configuration when it's behind a proxy, otherwise this request's.</summary>
    public static string PublicUrl(HttpContext context, IConfiguration configuration)
        => (configuration["PublicUrl"] is { Length: > 0 } configured ? configured : $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}").TrimEnd('/');
}
