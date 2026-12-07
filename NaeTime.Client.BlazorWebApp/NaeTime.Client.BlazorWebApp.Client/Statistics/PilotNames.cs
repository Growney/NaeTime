using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

public static class PilotNames
{
    public static string Get(IEnumerable<Pilot> pilots, Guid pilotId)
    {
        Pilot? pilot = pilots.FirstOrDefault(x => x.Id == pilotId);
        if (pilot == null)
        {
            return "[Unknown Pilot]";
        }
        return pilot.Callsign ?? pilot.Firstname ?? pilot.Lastname ?? "[No Name]";
    }

    public static string? FullName(IEnumerable<Pilot> pilots, Guid pilotId)
    {
        Pilot? pilot = pilots.FirstOrDefault(x => x.Id == pilotId);
        if (pilot == null)
        {
            return null;
        }
        string name = string.Join(' ', new[] { pilot.Firstname, pilot.Lastname }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }
}
