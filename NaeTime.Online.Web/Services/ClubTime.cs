namespace NaeTime.Online.Web.Services;

/// <summary>Shows times in the club's own time zone, as that's where its sessions are flown.</summary>
public static class ClubTime
{
    public const string DefaultTimeZone = "UTC";

    public static TimeZoneInfo GetTimeZone(string? timeZoneId)
        => timeZoneId != null && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone) ? zone : TimeZoneInfo.Utc;

    public static DateTime ToClubTime(DateTime utc, string? timeZoneId) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), GetTimeZone(timeZoneId));

    public static DateTime ToUtc(DateTime clubTime, string? timeZoneId) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(clubTime, DateTimeKind.Unspecified), GetTimeZone(timeZoneId));

    /// <summary>The IANA id of the time zone, rejecting ones this server doesn't know.</summary>
    public static string ValidateTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return DefaultTimeZone;
        }
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone))
        {
            throw new ArgumentException("That time zone isn't recognised.", nameof(timeZoneId));
        }
        return zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out string? iana) ? iana : zone.Id;
    }

    /// <summary>Time zones to pick from, by IANA id.</summary>
    public static IReadOnlyList<(string Id, string Name)> GetTimeZones()
        => TimeZoneInfo.GetSystemTimeZones()
            .Select(x => (Id: x.HasIanaId ? x.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(x.Id, out string? iana) ? iana : x.Id, x.DisplayName, x.BaseUtcOffset))
            .DistinctBy(x => x.Id)
            .OrderBy(x => x.BaseUtcOffset).ThenBy(x => x.Id)
            .Select(x => (x.Id, $"{x.Id} ({x.DisplayName})"))
            .ToList();
}
