using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Web.Domain;
using NaeTime.Online.Web.Identity;
using NaeTime.Online.Web.Services;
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

        // Sessions in clubs the user organises, from a couple of days ago on, soonest first.
        api.MapGet(OnlineApiRoutes.LinkableSessions, (ClaimsPrincipal user, ClubDirectoryProjection directory) =>
        {
            string userId = user.GetUserId()!;
            DateTime from = DateTime.UtcNow.AddDays(-2);
            List<OnlineLinkableSession> sessions = directory.GetClubsOrganisedBy(userId)
                .SelectMany(club => directory.GetSessions(club.Id).Where(x => !x.IsCancelled && x.StartsUtc >= from).Select(session => (club, session)))
                .OrderBy(x => x.session.StartsUtc)
                .Select(x => new OnlineLinkableSession(x.session.Id, x.club.Id, x.club.Name, x.session.Name, x.session.StartsUtc, x.session.Location,
                    x.session.Link?.ClientSessionId, x.session.Link?.ClientSessionName, x.session.Link?.DeviceName))
                .ToList();
            return Results.Ok(sessions);
        });

        api.MapPost("api/sessions/{sessionId:guid}/link", async (Guid sessionId, LinkSessionRequest request, ClaimsPrincipal user, HttpContext context,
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
            if (session.IsCancelled)
            {
                return Results.BadRequest("The session was cancelled.");
            }

            Guid linkId = await clubs.LinkSession(sessionId, request.ClientSessionId, request.ClientSessionName, request.DeviceName, user.GetUserId()!);
            string resultsUrl = $"{PublicUrl(context, configuration)}/sessions/{sessionId}/results";
            return Results.Ok(new LinkSessionResponse(sessionId, linkId, session.Name, club.Name, resultsUrl));
        });

        api.MapGet("api/links/{linkId:guid}/sync", (Guid linkId, ClaimsPrincipal user, ClubDirectoryProjection directory) =>
            Authorise(linkId, user, directory, out SessionLinkView? link) ?? Results.Ok(new LinkSyncState(linkId, link!.LastSyncUtc)));

        // The link's integration events, in order. A 409 means they don't fit what's here, so the device starts the link again.
        api.MapPost("api/links/{linkId:guid}/events", (Guid linkId, SyncedEventBatch batch, ClaimsPrincipal user, ClubDirectoryProjection directory, LinkedTimingSyncService sync)
            => Apply(linkId, user, directory, link => sync.Apply(link, batch)));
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
