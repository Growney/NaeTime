using System.Collections.Concurrent;

namespace NaeTime.Online.Web.Domain;

/// <param name="Email">
/// The account's email address, which devices match their pilots to this one by. Only shown to the pilot, and given to the devices
/// timing sessions they sign up for; devices sync the pilot's id, never the address.
/// </param>
public record PilotView(Guid Id, string UserId, string Email, string? Firstname, string? Lastname, string? Callsign, string? Colour)
{
    /// <summary>The pilot has said what they fly as, so they can sign up for sessions.</summary>
    public bool IsComplete => !string.IsNullOrWhiteSpace(Callsign);

    public string DisplayName => Callsign ?? FullName ?? "Unnamed pilot";

    public string? FullName => string.Join(' ', new[] { Firstname, Lastname }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } name ? name : null;
}

/// <summary>Every user's pilot, by pilot, user and email. Kept up to date from the event store.</summary>
public class PilotDirectoryProjection
{
    private readonly ConcurrentDictionary<Guid, PilotView> _pilots = new();
    private readonly ConcurrentDictionary<string, Guid> _byUser = new();
    private readonly ConcurrentDictionary<string, Guid> _byEmail = new();

    public PilotView? GetPilot(Guid id) => _pilots.TryGetValue(id, out PilotView? pilot) ? pilot : null;
    /// <summary>The pilot with the (normalised) email address.</summary>
    public PilotView? GetPilotByEmail(string email) => _byEmail.TryGetValue(email, out Guid id) ? GetPilot(id) : null;
    public PilotView? GetPilotForUser(string? userId) => userId != null && _byUser.TryGetValue(userId, out Guid id) ? GetPilot(id) : null;

    /// <summary>Waits briefly for a change that was just saved to reach the projection, so the page shown next includes it.</summary>
    public async Task WaitFor(Func<PilotDirectoryProjection, bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(3);
        while (!condition(this) && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    private void When(PilotProfileCreated created)
    {
        _pilots[created.PilotId] = new PilotView(created.PilotId, created.UserId, created.Email, null, null, null, null);
        _byUser[created.UserId] = created.PilotId;
        _byEmail[created.Email] = created.PilotId;
    }

    private void When(PilotProfileDetailsChanged changed)
        => Update(changed.PilotId, x => x with { Firstname = changed.Firstname, Lastname = changed.Lastname, Callsign = changed.Callsign, Colour = changed.Colour });

    private void When(PilotProfileEmailChanged changed)
    {
        if (GetPilot(changed.PilotId) is PilotView pilot)
        {
            _byEmail.TryRemove(KeyValuePair.Create(pilot.Email, pilot.Id));
        }
        _byEmail[changed.Email] = changed.PilotId;
        Update(changed.PilotId, x => x with { Email = changed.Email });
    }

    private void Update(Guid id, Func<PilotView, PilotView> update)
    {
        if (_pilots.TryGetValue(id, out PilotView? pilot))
        {
            _pilots[id] = update(pilot);
        }
    }
}
