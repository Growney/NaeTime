using System.Net;

namespace NaeTime.Command.Abstractions;

/// <summary>
/// Validates the host of a network device, which can be an IP address or a domain name
/// (e.g. "192.168.1.4", "naetimenode-a1b2" or "naetimenode-a1b2.local").
/// </summary>
public static class NetworkHost
{
    /// <summary>
    /// Trims the host and lower-cases domain names, as DNS names are case insensitive.
    /// </summary>
    public static string Normalize(string? host)
    {
        string trimmed = host?.Trim() ?? string.Empty;
        return IPAddress.TryParse(trimmed, out _) ? trimmed : trimmed.ToLowerInvariant();
    }

    public static bool IsValid(string? host) => GetValidationError(host) == null;

    /// <summary>
    /// Returns a user readable reason the host is invalid, or null if it is valid.
    /// </summary>
    public static string? GetValidationError(string? host)
    {
        string normalized = Normalize(host);
        if (normalized.Length == 0)
        {
            return "Enter an IP address or domain name";
        }

        // Anything made only of digits and dots must be a full IPv4 address, so a
        // partly typed address like "192.168.1" is not accepted as a domain name.
        bool looksLikeIPv4 = normalized.All(c => char.IsAsciiDigit(c) || c == '.');
        if (looksLikeIPv4)
        {
            return normalized.Split('.').Length == 4 && IPAddress.TryParse(normalized, out _)
                ? null
                : "Not a valid IP address";
        }

        if (normalized.Contains(':'))
        {
            return IPAddress.TryParse(normalized, out _) ? null : "Not a valid IP address";
        }

        return IsValidDomainName(normalized) ? null : "Not a valid domain name (use letters, numbers, '-' and '.')";
    }

    // RFC 1123: labels of 1-63 letters, digits or '-', not starting or ending with '-'
    private static bool IsValidDomainName(string name)
    {
        if (name.Length > 253)
        {
            return false;
        }

        foreach (string label in name.TrimEnd('.').Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }
            if (!label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return false;
            }
        }
        return true;
    }
}
