using System.Net.Mail;

namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// A pilot's email address identifies them everywhere: the same address on two NaeTime clients, or on a client and a NaeTime Online
/// account, is the same pilot. Addresses are compared in the form <see cref="Normalise"/> gives them.
/// </summary>
public static class PilotEmail
{
    public const int MaxLength = 254;

    /// <summary>The address trimmed and in lower case; null when there's none.</summary>
    /// <exception cref="ArgumentException">It isn't an email address.</exception>
    public static string? Normalise(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }
        string normalised = email.Trim().ToLowerInvariant();
        if (normalised.Length > MaxLength || !MailAddress.TryCreate(normalised, out MailAddress? address) || address.Address != normalised)
        {
            throw new ArgumentException($"{email.Trim()} isn't an email address.", nameof(email));
        }
        return normalised;
    }

    /// <summary>The address normalised, or null when there's none or it isn't one.</summary>
    public static string? TryNormalise(string? email)
    {
        try
        {
            return Normalise(email);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static bool AreSame(string? first, string? second)
        => TryNormalise(first) is string a && a == TryNormalise(second);
}
