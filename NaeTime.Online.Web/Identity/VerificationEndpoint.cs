using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using NaeTime.Online.Abstractions;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NaeTime.Online.Web.Identity;

/// <summary>
/// Approves or refuses a device code: the verification page's form posts here. It's a second end-user verification endpoint, so
/// OpenIddict checks the code before passing the request through.
/// </summary>
public static class VerificationEndpoint
{
    public const string DecisionPath = "/" + OnlineConstants.VerificationPath + "/decision";

    public static void MapVerificationDecision(this WebApplication app)
    {
        app.MapPost(DecisionPath, async ([FromForm] string decision, HttpContext context, UserManager<IdentityUser> users, IOpenIddictScopeManager scopes) =>
        {
            AuthenticateResult result = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (result is not { Succeeded: true } || result.Principal.GetClaim(Claims.ClientId) is null)
            {
                return Results.Redirect("/connect/verify");
            }

            if (decision != "approve")
            {
                // Tells OpenIddict the code was refused, so the device stops waiting.
                return Results.Forbid(new AuthenticationProperties { RedirectUri = "/connect/verify?denied=true" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
            }

            IdentityUser user = await users.GetUserAsync(context.User) ?? throw new InvalidOperationException("The signed in user couldn't be found.");
            System.Security.Claims.ClaimsPrincipal principal = OnlineIdentitySetup.CreatePrincipal(user, result.Principal.GetScopes());
            List<string> resources = [];
            await foreach (string resource in scopes.ListResourcesAsync(principal.GetScopes()))
            {
                resources.Add(resource);
            }
            principal.SetResources(resources);

            // Tells OpenIddict the code is approved; the device collects its tokens from the token endpoint.
            return Results.SignIn(principal, new AuthenticationProperties { RedirectUri = "/connect/verify?approved=true" }, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }).RequireAuthorization();
    }
}
