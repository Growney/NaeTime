using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NaeTime.Online.Web.Domain;
using NaeTime.Online.Web.Identity;
using NaeTime.Query.Abstractions.Models;
using System.Text.RegularExpressions;

namespace NaeTime.Online.Web.Services;

/// <summary>The commands users run on their pilot, and signing up for sessions.</summary>
public partial class PilotService(IAggregateRepository repository, PilotDirectoryProjection pilots, ClubDirectoryProjection directory, UserManager<IdentityUser> users,
    IOptions<OnlineEmailOptions> emailOptions)
{
    /// <summary>
    /// The pilot's email address can be matched to pilots on NaeTime clients: it's still their account's address and, when addresses are
    /// confirmed, it has been.
    /// </summary>
    public async Task<bool> IsEmailVerified(PilotView pilot)
    {
        IdentityUser? user = await users.FindByIdAsync(pilot.UserId).ConfigureAwait(false);
        return user != null
            && PilotEmail.TryNormalise(user.Email) == pilot.Email
            && (user.EmailConfirmed || !emailOptions.Value.RequireConfirmation);
    }

    /// <summary>The user's email address needs confirming before their pilot can be matched to pilots on NaeTime clients.</summary>
    public async Task<bool> NeedsEmailConfirmation(string userId)
        => emailOptions.Value.RequireConfirmation && await users.FindByIdAsync(userId).ConfigureAwait(false) is { EmailConfirmed: false };

    /// <summary>Sets up or changes the user's pilot. Their account's email address identifies them as a pilot.</summary>
    public async Task<PilotView> SaveProfile(string userId, string? firstname, string? lastname, string? callsign, string? colour)
    {
        string email = await GetAccountEmail(userId).ConfigureAwait(false);
        string requiredCallsign = Clean(callsign, "callsign") ?? throw new ArgumentException("A callsign is needed.", nameof(callsign));
        string? cleanFirstname = Clean(firstname, "first name");
        string? cleanLastname = Clean(lastname, "last name");
        string? cleanColour = string.IsNullOrWhiteSpace(colour) ? null : HexColour().IsMatch(colour.Trim()) ? colour.Trim() : throw new ArgumentException("That colour isn't a hex colour.", nameof(colour));

        Guid id = pilots.GetPilotForUser(userId)?.Id ?? Guid.NewGuid();
        await ConcurrencyException.Retry(async () =>
        {
            PilotProfile profile = await repository.Get<PilotProfile, Guid>(id).ConfigureAwait(false)
                ?? repository.CreateNew(() => new PilotProfile(id, userId, email));
            profile.ChangeEmail(email);
            profile.ChangeDetails(cleanFirstname, cleanLastname, requiredCallsign, cleanColour);
            await repository.Save<PilotProfile, Guid>(profile).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await pilots.WaitFor(x => x.GetPilot(id) is PilotView pilot && pilot.Callsign == requiredCallsign && pilot.Email == email).ConfigureAwait(false);
        return pilots.GetPilot(id)!;
    }

    /// <summary>
    /// The user's pilot, with the email address their account has now: it can be changed on the account's pages, which don't know about
    /// pilots. Null when they haven't set one up.
    /// </summary>
    public async Task<PilotView?> GetPilot(string userId)
    {
        if (pilots.GetPilotForUser(userId) is not PilotView pilot)
        {
            return null;
        }
        string email = await GetAccountEmail(userId).ConfigureAwait(false);
        if (email == pilot.Email)
        {
            return pilot;
        }
        await ConcurrencyException.Retry(async () =>
        {
            PilotProfile profile = await repository.Get<PilotProfile, Guid>(pilot.Id).ConfigureAwait(false) ?? throw new InvalidOperationException("The pilot wasn't saved.");
            profile.ChangeEmail(email);
            await repository.Save<PilotProfile, Guid>(profile).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await pilots.WaitFor(x => x.GetPilot(pilot.Id)?.Email == email).ConfigureAwait(false);
        return pilots.GetPilot(pilot.Id);
    }

    /// <summary>Signs the user's pilot up for the session.</summary>
    /// <exception cref="InvalidOperationException">They haven't set up their pilot, or the session was cancelled.</exception>
    public async Task SignUp(Guid sessionId, string userId)
    {
        PilotView pilot = await GetPilot(userId).ConfigureAwait(false) is { IsComplete: true } complete
            ? complete
            : throw new InvalidOperationException("Set up your pilot before signing up for sessions.");
        if (!await IsEmailVerified(pilot).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Confirm your email address before signing up for sessions: it's how the club's timing matches you to your pilot.");
        }
        await UpdateSession(sessionId, session => session.SignUp(pilot.Id), x => x.GetSession(sessionId)?.IsSignedUp(pilot.Id) == true).ConfigureAwait(false);
    }

    public async Task Withdraw(Guid sessionId, string userId)
    {
        if (pilots.GetPilotForUser(userId) is not PilotView pilot)
        {
            return;
        }
        await UpdateSession(sessionId, session => session.Withdraw(pilot.Id), x => x.GetSession(sessionId)?.IsSignedUp(pilot.Id) == false).ConfigureAwait(false);
    }

    private async Task UpdateSession(Guid sessionId, Action<ClubSession> update, Func<ClubDirectoryProjection, bool> applied)
    {
        await ConcurrencyException.Retry(async () =>
        {
            ClubSession session = await repository.Get<ClubSession, Guid>(sessionId).ConfigureAwait(false) ?? throw new ArgumentException("The session doesn't exist.", nameof(sessionId));
            update(session);
            await repository.Save<ClubSession, Guid>(session).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await directory.WaitFor(applied).ConfigureAwait(false);
    }

    private async Task<string> GetAccountEmail(string userId)
    {
        IdentityUser user = await users.FindByIdAsync(userId).ConfigureAwait(false) ?? throw new InvalidOperationException("Your account couldn't be found.");
        return PilotEmail.TryNormalise(user.Email) ?? throw new InvalidOperationException("Your account needs an email address to identify you as a pilot.");
    }

    private static string? Clean(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        value = value.Trim();
        return value.Length <= PilotProfile.MaxNameLength ? value : throw new ArgumentException($"The {name} can be at most {PilotProfile.MaxNameLength} characters.", name);
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$")]
    private static partial Regex HexColour();
}
