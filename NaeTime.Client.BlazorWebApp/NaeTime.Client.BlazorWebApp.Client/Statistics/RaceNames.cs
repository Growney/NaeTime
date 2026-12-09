using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

public static class RaceNames
{
    /// <summary>
    /// The race's name among the session's <paramref name="races"/>: finished races are numbered as they are in the session results
    /// (counting finished races in start order); other races are named by their status.
    /// </summary>
    public static string Get(IEnumerable<OpenPracticeRace> races, OpenPracticeRace? race)
    {
        if (race is null)
        {
            return "Race";
        }
        return race.Status switch
        {
            OpenPracticeRaceStatus.Finished => $"Race {races.Where(x => x.Status == OpenPracticeRaceStatus.Finished).OrderBy(x => x.StartUtcTime).TakeWhile(x => x.RaceId != race.RaceId).Count() + 1}",
            OpenPracticeRaceStatus.Cancelled => "Cancelled race",
            _ => "Current race",
        };
    }
}
