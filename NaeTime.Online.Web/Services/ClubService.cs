using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Online.Web.Domain;
using System.Text;
using System.Text.RegularExpressions;

namespace NaeTime.Online.Web.Services;

/// <summary>The commands organisers run on clubs and their sessions.</summary>
public partial class ClubService(IAggregateRepository repository, ClubDirectoryProjection directory)
{
    public async Task<ClubView> CreateClub(string name, string? description, string timeZoneId, string userId, string userName)
    {
        name = RequireText(name, "name");
        string slug = UniqueSlug(name);
        Guid id = Guid.NewGuid();

        Club club = repository.CreateNew(() => new Club(id, name, slug, Clean(description), ClubTime.ValidateTimeZone(timeZoneId), userId, userName));
        await repository.Save<Club, Guid>(club).ConfigureAwait(false);

        await directory.WaitFor(x => x.GetClub(id) is { Organisers.Count: > 0 }).ConfigureAwait(false);
        return directory.GetClub(id)!;
    }

    public Task ChangeClubDetails(Guid clubId, string name, string? description, string timeZoneId)
        => UpdateClub(clubId, club => club.ChangeDetails(RequireText(name, "name"), Clean(description), ClubTime.ValidateTimeZone(timeZoneId)),
            x => x.GetClub(clubId)?.Name == name.Trim());

    public Task AddOrganiser(Guid clubId, string userId, string userName)
        => UpdateClub(clubId, club => club.AddOrganiser(userId, userName), x => x.GetClub(clubId)?.IsOrganiser(userId) == true);

    public Task RemoveOrganiser(Guid clubId, string userId)
        => UpdateClub(clubId, club => club.RemoveOrganiser(userId), x => x.GetClub(clubId)?.IsOrganiser(userId) == false);

    public async Task<Guid> ScheduleSession(Guid clubId, string name, DateTime startsUtc, string? location, string? description)
    {
        _ = directory.GetClub(clubId) ?? throw new ArgumentException("The club doesn't exist.", nameof(clubId));
        Guid id = Guid.NewGuid();
        ClubSession session = repository.CreateNew(() => new ClubSession(id, clubId, RequireText(name, "name"), DateTime.SpecifyKind(startsUtc, DateTimeKind.Utc), Clean(location), Clean(description)));
        await repository.Save<ClubSession, Guid>(session).ConfigureAwait(false);
        await directory.WaitFor(x => x.GetSession(id) != null).ConfigureAwait(false);
        return id;
    }

    public Task ChangeSessionDetails(Guid sessionId, string name, DateTime startsUtc, string? location, string? description)
        => UpdateSession(sessionId, session => session.ChangeDetails(RequireText(name, "name"), DateTime.SpecifyKind(startsUtc, DateTimeKind.Utc), Clean(location), Clean(description)),
            x => x.GetSession(sessionId)?.StartsUtc == DateTime.SpecifyKind(startsUtc, DateTimeKind.Utc) && x.GetSession(sessionId)?.Name == name.Trim());

    public Task CancelSession(Guid sessionId) => UpdateSession(sessionId, session => session.Cancel(), x => x.GetSession(sessionId)?.IsCancelled == true);

    /// <summary>
    /// Publishes a session a NaeTime client created to the club: schedules a club session for it, with the client session's id and
    /// starting now, timed by the device. Publishing it again changes nothing, so the device can retry. Returns the link to sync its
    /// timing to.
    /// </summary>
    /// <exception cref="SessionTimedElsewhereException">The session is in another club, or another device is timing it.</exception>
    public async Task<Guid> PublishSession(Guid clubId, Guid clientSessionId, string name, Guid trackId, string? trackName, Guid deviceId, string? deviceName, string userId)
    {
        _ = directory.GetClub(clubId) ?? throw new ArgumentException("The club doesn't exist.", nameof(clubId));
        // A device's session names aren't limited as the site's are, so a long one is cut short rather than refused.
        string sessionName = RequireText(Truncate(name?.Trim()), "name");
        Guid linkId = Guid.Empty;
        await ConcurrencyException.Retry(async () =>
        {
            ClubSession session = await repository.Get<ClubSession, Guid>(clientSessionId).ConfigureAwait(false)
                ?? repository.CreateNew(() => new ClubSession(clientSessionId, clubId, sessionName, DateTime.UtcNow, null, null));
            if (session.ClubId != clubId)
            {
                throw new SessionTimedElsewhereException("That session is already published to another club.");
            }
            linkId = session.StartTiming(clientSessionId, sessionName, deviceId, Clean(deviceName), trackId, Clean(trackName), userId);
            await repository.Save<ClubSession, Guid>(session).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await directory.WaitFor(x => x.GetSession(clientSessionId)?.Link?.LinkId == linkId).ConfigureAwait(false);
        return linkId;
    }

    /// <summary>Starts timing the club session on a NaeTime client's session, returning the link to sync its timing to.</summary>
    /// <exception cref="SessionTimedElsewhereException">Another device is timing it.</exception>
    public async Task<Guid> StartSession(Guid sessionId, Guid clientSessionId, Guid trackId, string? trackName, Guid deviceId, string? deviceName, string userId)
    {
        Guid linkId = Guid.Empty;
        await UpdateSession(sessionId, session => linkId = session.StartTiming(clientSessionId, session.Name, deviceId, Clean(deviceName), trackId, Clean(trackName), userId),
            x => x.GetSession(sessionId)?.Link?.LinkId == linkId).ConfigureAwait(false);
        return linkId;
    }

    /// <summary>Releases the session from the device timing it, so another can start it.</summary>
    public Task ReleaseSession(Guid sessionId) => UpdateSession(sessionId, session => session.Release(), x => x.GetSession(sessionId)?.Link == null);

    private static string Truncate(string? value) => value is { Length: > 120 } ? value[..120].TrimEnd() : value ?? string.Empty;

    private async Task UpdateClub(Guid clubId, Action<Club> update, Func<ClubDirectoryProjection, bool> applied)
    {
        await ConcurrencyException.Retry(async () =>
        {
            Club club = await repository.Get<Club, Guid>(clubId).ConfigureAwait(false) ?? throw new ArgumentException("The club doesn't exist.", nameof(clubId));
            update(club);
            await repository.Save<Club, Guid>(club).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await directory.WaitFor(applied).ConfigureAwait(false);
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

    private string UniqueSlug(string name)
    {
        string normalised = name.Normalize(NormalizationForm.FormD);
        StringBuilder ascii = new();
        foreach (char c in normalised)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                ascii.Append(char.ToLowerInvariant(c));
            }
        }
        string slug = NonSlugCharacters().Replace(ascii.ToString(), "-").Trim('-');
        if (slug.Length == 0)
        {
            slug = "club";
        }
        if (slug.Length > 60)
        {
            slug = slug[..60].TrimEnd('-');
        }
        string candidate = slug;
        for (int i = 2; directory.GetClubBySlug(candidate) != null || ReservedSlugs.Contains(candidate); i++)
        {
            candidate = $"{slug}-{i}";
        }
        return candidate;
    }

    private static readonly HashSet<string> ReservedSlugs = ["create", "mine"];

    private static string RequireText(string? value, string name)
    {
        string? cleaned = Clean(value);
        if (cleaned == null)
        {
            throw new ArgumentException($"A {name} is needed.", name);
        }
        if (cleaned.Length > 120)
        {
            throw new ArgumentException($"The {name} can be at most 120 characters.", name);
        }
        return cleaned;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharacters();
}
