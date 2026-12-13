using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace NaeTime.Online.Web.Data;

/// <summary>
/// User accounts (ASP.NET Core Identity) and OpenIddict's applications, authorizations and tokens. Clubs, sessions and timing are
/// event sourced in EventDbLite instead.
/// </summary>
public class OnlineIdentityDbContext(DbContextOptions<OnlineIdentityDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
}
