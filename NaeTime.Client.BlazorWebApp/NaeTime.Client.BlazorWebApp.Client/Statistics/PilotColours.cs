using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

/// <summary>
/// Gives every pilot a stable chart colour. A pilot's own colour wins; otherwise slots of a
/// colour-blind-validated categorical palette (dark-mode steps) are handed out in session order.
/// Slots are never cycled - beyond the palette, pilots fall back to neutral grey and rely on labels.
/// </summary>
public class PilotColours
{
    public static readonly string[] Palette =
    [
        "#338ced", // blue
        "#e76624", // orange
        "#00a888", // aqua
        "#d28e05", // yellow
        "#e24d8b", // magenta
        "#0aac23", // green
        "#9887ef", // violet
        "#eb6263", // red
    ];

    public const string Overflow = "#8c8c8c";

    private readonly Dictionary<Guid, string> _colours = new();

    public PilotColours(IEnumerable<Guid> pilotOrder, IEnumerable<Pilot> pilots)
    {
        Dictionary<Guid, Pilot> lookup = pilots.ToDictionary(x => x.Id);
        int slot = 0;
        foreach (Guid pilotId in pilotOrder)
        {
            if (_colours.ContainsKey(pilotId))
            {
                continue;
            }
            if (lookup.TryGetValue(pilotId, out Pilot? pilot) && !string.IsNullOrWhiteSpace(pilot.Colour))
            {
                _colours[pilotId] = pilot.Colour!;
                continue;
            }
            _colours[pilotId] = slot < Palette.Length ? Palette[slot] : Overflow;
            slot++;
        }
    }

    public string this[Guid pilotId] => _colours.TryGetValue(pilotId, out string? colour) ? colour : Overflow;
}
