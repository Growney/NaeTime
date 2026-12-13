using EventDbLite.Aggregates;

namespace NaeTime.Online.Web.Domain;

/// <summary>
/// A user's pilot: what they fly as, which they need to sign up for sessions. Identified everywhere by their account's email address,
/// which NaeTime clients match to their own pilots.
/// </summary>
public class PilotProfile : AggregateRoot<Guid>
{
    public const int MaxNameLength = 60;

    public string UserId { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string? Firstname { get; private set; }
    public string? Lastname { get; private set; }
    public string? Callsign { get; private set; }
    public string? Colour { get; private set; }

    public PilotProfile()
    {
    }

    public PilotProfile(Guid id, string userId, string email)
    {
        Raise(new PilotProfileCreated(id, userId, email, DateTime.UtcNow));
    }

    public void ChangeDetails(string? firstname, string? lastname, string callsign, string? colour)
    {
        if (firstname != Firstname || lastname != Lastname || callsign != Callsign || colour != Colour)
        {
            Raise(new PilotProfileDetailsChanged(Id, firstname, lastname, callsign, colour));
        }
    }

    public void ChangeEmail(string email)
    {
        if (email != Email)
        {
            Raise(new PilotProfileEmailChanged(Id, email));
        }
    }

    private void When(PilotProfileCreated created)
    {
        Id = created.PilotId;
        UserId = created.UserId;
        Email = created.Email;
    }

    private void When(PilotProfileDetailsChanged changed)
    {
        Firstname = changed.Firstname;
        Lastname = changed.Lastname;
        Callsign = changed.Callsign;
        Colour = changed.Colour;
    }

    private void When(PilotProfileEmailChanged changed) => Email = changed.Email;
}
