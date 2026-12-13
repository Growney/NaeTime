using EventDbLite.Aggregates;
using NaeTime.Events.Domain;
using System.Security.Cryptography;
using System.Text;

namespace NaeTime.Command.Aggregates;
public class Pilot : AggregateRoot<Guid>
{
    public Pilot()
    {

    }
    public Pilot(Guid id)
    {
        Raise(new PilotRegistered(id));
    }

    private string? _email;
    private Guid? _onlinePilotId;

    private void When(PilotRegistered registered)
    {
        Id = registered.PilotId;
    }

    private void When(PilotEmailChanged changed) => _email = changed.Email;
    private void When(PilotOnlinePilotChanged changed) => _onlinePilotId = changed.OnlinePilotId;

    /// <summary>
    /// Changes the email address the pilot is matched to their NaeTime Online pilot by; null or blank removes it. The pilot they were
    /// matched to by the old address no longer holds, so the match is dropped until they're matched again.
    /// </summary>
    /// <exception cref="ArgumentException">It isn't an email address.</exception>
    public void ChangeEmail(string? email)
    {
        string? normalised = Query.Abstractions.Models.PilotEmail.Normalise(email);
        if (normalised == _email)
        {
            return;
        }
        Raise(new PilotEmailChanged(Id, normalised));
        LinkOnlinePilot(null);
    }

    /// <summary>Records the NaeTime Online pilot this pilot was matched to, whose id is synced in place of their email; null drops the match.</summary>
    public void LinkOnlinePilot(Guid? onlinePilotId)
    {
        if (onlinePilotId != _onlinePilotId)
        {
            Raise(new PilotOnlinePilotChanged(Id, onlinePilotId));
        }
    }

    public void ChangeCallsign(string? callsign)
    {
        Raise(new PilotCallsignAssigned(Id, callsign));
    }
    public void ChangeBindingPhrase(string bindingPhrase)
    {
        byte[] hashPhrase = HashBindingPhrase(bindingPhrase);

        Raise(new PilotBindingPhraseChanged(Id, hashPhrase));
    }
    private static byte[] HashBindingPhrase(string bindPhrase)
    {
        // Create the input string
        string input = $"-DMY_BINDING_PHRASE=\"{bindPhrase}\"";

        // Compute the MD5 hash
        using MD5 md5 = MD5.Create();
        byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(input));

        // Take the first 6 bytes of the hash
        byte[] bindingPhraseHash = hash.Take(6).ToArray();

        // Adjust the first byte if it is odd
        if ((bindingPhraseHash[0] % 2) == 1)
        {
            bindingPhraseHash[0] -= 0x01;
        }

        return bindingPhraseHash;
    }
    public void RemoveBindingPhrase()
    {
        Raise(new PilotBindingPhraseRemoved(Id));
    }
    public void ChangeColour(string? colour)
    {
        Raise(new PilotColourChanged(Id, string.IsNullOrWhiteSpace(colour) ? null : colour));
    }
    public void RenamePilot(string? firstName, string? lastName)
    {
        Raise(new PilotRenamed(Id, firstName, lastName));
    }
}
