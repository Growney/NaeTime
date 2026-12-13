using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NaeTime.Online.Web.Identity;

public static class UserExtensions
{
    /// <summary>The user's id, from either the site's cookie or a NaeTime client's access token.</summary>
    public static string? GetUserId(this ClaimsPrincipal user)
        => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue(Claims.Subject);

    public static string GetUserName(this ClaimsPrincipal user)
        => user.Identity?.Name ?? user.FindFirstValue(Claims.Name) ?? "Unknown";
}
