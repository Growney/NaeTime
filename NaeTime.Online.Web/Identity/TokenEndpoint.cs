using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using NaeTime.Online.Abstractions;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NaeTime.Online.Web.Identity;

public static class TokenEndpoint
{
    /// <summary>
    /// Issues tokens for an approved device code, and refreshes them. OpenIddict has already checked the code or refresh token; this
    /// checks the user can still sign in and refreshes their details in the new tokens.
    /// </summary>
    public static void MapOnlineTokenEndpoint(this WebApplication app)
    {
        app.MapPost("/" + OnlineConstants.TokenPath, async (HttpContext context, UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) =>
        {
            OpenIddictRequest request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenIddict request couldn't be read.");
            if (!request.IsDeviceCodeGrantType() && !request.IsRefreshTokenGrantType())
            {
                return Forbid(Errors.UnsupportedGrantType, "That grant type isn't supported.");
            }

            AuthenticateResult result = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            IdentityUser? user = result.Principal?.GetClaim(Claims.Subject) is string userId ? await users.FindByIdAsync(userId) : null;
            if (user == null || !await signIn.CanSignInAsync(user))
            {
                return Forbid(Errors.InvalidGrant, "The account can no longer sign in.");
            }

            ClaimsPrincipal principal = OnlineIdentitySetup.CreatePrincipal(user, result.Principal!.GetScopes());
            return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }).DisableAntiforgery();
    }

    private static IResult Forbid(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
