using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

/// <summary>
/// A pilot's result in one race.
/// </summary>
/// <param name="Position">Finishing position; pilots that didn't finish are placed behind every finisher by how far they got.</param>
/// <param name="Holeshot">Time from the start to the pilot's whole shot (first pass of the gate).</param>
/// <param name="GapToWinner">How far behind the winner the pilot finished; null for the winner and pilots that didn't finish.</param>
/// <param name="GapToNext">How far behind the pilot in front they finished; null for the winner and pilots that didn't finish.</param>
public record RaceResultRow(int Position, OpenPracticeRacePilot Pilot, TimeSpan? Holeshot, TimeSpan? FastestLap, TimeSpan? AverageLap, TimeSpan? GapToWinner, TimeSpan? GapToNext)
{
    public Guid PilotId => Pilot.PilotId;
    public bool IsFinished => Pilot.IsFinished;
}

/// <param name="Number">The race's number in the session, counting finished races from 1.</param>
public record RaceResultSummary(int Number, OpenPracticeRace Race, IReadOnlyList<RaceResultRow> Rows)
{
    /// <summary>A race with only one pilot has nobody to beat, so doesn't count towards wins, podiums or head to heads.</summary>
    public bool IsContested => Rows.Count >= 2;
    public RaceResultRow? Winner => Rows.FirstOrDefault(x => x.Position == 1 && x.IsFinished);
    /// <summary>The gap between first and second when both finished.</summary>
    public TimeSpan? WinningMargin => Rows.Count >= 2 && Rows[1].IsFinished ? Rows[1].GapToWinner : null;
}

/// <summary>
/// How a pilot fared against one opponent in the races they both flew.
/// </summary>
public record HeadToHead(Guid OpponentId, int Races, int Won, int Lost);

/// <summary>
/// A pilot's record across every race they flew in the session.
/// </summary>
public class PilotRaceStatistics
{
    public Guid PilotId { get; }
    /// <summary>The pilot's result in each race, oldest first.</summary>
    public IReadOnlyList<(RaceResultSummary Race, RaceResultRow Result)> Entries { get; }

    public int RaceCount => Entries.Count;
    public int ContestedCount => Entries.Count(x => x.Race.IsContested);
    public int Wins => Entries.Count(x => x.Race.IsContested && x.Result.Position == 1 && x.Result.IsFinished);
    public int Podiums => Entries.Count(x => x.Race.IsContested && x.Result.Position <= 3 && x.Result.IsFinished);
    public int Finishes => Entries.Count(x => x.Result.IsFinished);
    public int DidNotFinish => RaceCount - Finishes;
    public double? WinRate => ContestedCount == 0 ? null : 100.0 * Wins / ContestedCount;
    public double? AveragePosition => ContestedCount == 0 ? null : Entries.Where(x => x.Race.IsContested).Average(x => x.Result.Position);
    public TimeSpan? BestHoleshot => Entries.Select(x => x.Result.Holeshot).Where(x => x.HasValue).Min();
    public TimeSpan? AverageHoleshot => Average(Entries.Select(x => x.Result.Holeshot));
    public TimeSpan? FastestLap => Entries.Select(x => x.Result.FastestLap).Where(x => x.HasValue).Min();
    public IReadOnlyList<TimeSpan> RaceLaps => Entries.SelectMany(x => x.Result.Pilot.Laps.Select(lap => lap.Duration)).ToList();
    public TimeSpan? AverageLap => RaceLaps.Count == 0 ? null : TimeSpan.FromTicks((long)RaceLaps.Average(x => x.Ticks));
    public int LapCount => RaceLaps.Count;
    public IReadOnlyList<HeadToHead> HeadToHeads { get; }

    /// <summary>
    /// The pilot's best race time for each race length, as races over different lap counts can't be compared.
    /// </summary>
    public IReadOnlyDictionary<uint, TimeSpan> BestRaceTimes => Entries
        .Where(x => x.Result.Pilot.RaceTime.HasValue)
        .GroupBy(x => x.Race.Race.LapCount)
        .ToDictionary(x => x.Key, x => x.Min(entry => entry.Result.Pilot.RaceTime!.Value));

    public PilotRaceStatistics(Guid pilotId, IReadOnlyList<(RaceResultSummary Race, RaceResultRow Result)> entries)
    {
        PilotId = pilotId;
        Entries = entries;

        Dictionary<Guid, (int Races, int Won, int Lost)> headToHeads = new();
        foreach ((RaceResultSummary race, RaceResultRow result) in entries.Where(x => x.Race.IsContested))
        {
            foreach (RaceResultRow opponent in race.Rows.Where(x => x.PilotId != pilotId))
            {
                (int races, int won, int lost) = headToHeads.GetValueOrDefault(opponent.PilotId);
                bool beat = result.Position < opponent.Position;
                headToHeads[opponent.PilotId] = (races + 1, won + (beat ? 1 : 0), lost + (beat ? 0 : 1));
            }
        }
        HeadToHeads = headToHeads
            .Select(x => new HeadToHead(x.Key, x.Value.Races, x.Value.Won, x.Value.Lost))
            .OrderByDescending(x => x.Races)
            .ThenByDescending(x => x.Won)
            .ToList();
    }

    private static TimeSpan? Average(IEnumerable<TimeSpan?> values)
    {
        List<TimeSpan> present = values.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        return present.Count == 0 ? null : TimeSpan.FromTicks((long)present.Average(x => x.Ticks));
    }
}

/// <summary>
/// The results of every finished impromptu race in a session and each pilot's record across them.
/// Races that were cancelled or are still running aren't included.
/// </summary>
public class RaceStatistics
{
    public static readonly RaceStatistics Empty = Calculate([]);

    /// <summary>Finished races, oldest first.</summary>
    public IReadOnlyList<RaceResultSummary> Races { get; }
    public IReadOnlyDictionary<Guid, PilotRaceStatistics> Pilots { get; }
    public bool HasRaces => Races.Count > 0;

    /// <summary>Pilots ordered by wins, then podiums, then average position.</summary>
    public IReadOnlyList<PilotRaceStatistics> Standings => Pilots.Values
        .OrderByDescending(x => x.Wins)
        .ThenByDescending(x => x.Podiums)
        .ThenBy(x => x.AveragePosition ?? double.MaxValue)
        .ThenByDescending(x => x.RaceCount)
        .ToList();

    public (Guid PilotId, TimeSpan Time, int RaceNumber)? FastestHoleshot { get; }
    public (Guid PilotId, TimeSpan Time, int RaceNumber)? FastestLap { get; }
    public (RaceResultSummary Race, TimeSpan Margin)? ClosestFinish { get; }
    public PilotRaceStatistics? MostWins => Pilots.Values.Where(x => x.Wins > 0).OrderByDescending(x => x.Wins).ThenByDescending(x => x.WinRate).FirstOrDefault();
    public int TotalRaceLaps => Races.Sum(race => race.Rows.Sum(row => row.Pilot.LapsCompleted));

    private RaceStatistics(IReadOnlyList<RaceResultSummary> races)
    {
        Races = races;
        Pilots = races
            .SelectMany(race => race.Rows.Select(row => (Race: race, Result: row)))
            .GroupBy(x => x.Result.PilotId)
            .ToDictionary(x => x.Key, x => new PilotRaceStatistics(x.Key, x.ToList()));

        FastestHoleshot = races
            .SelectMany(race => race.Rows.Where(row => row.Holeshot.HasValue).Select(row => (row.PilotId, Time: row.Holeshot!.Value, RaceNumber: race.Number)))
            .OrderBy(x => x.Time)
            .Cast<(Guid, TimeSpan, int)?>()
            .FirstOrDefault();
        FastestLap = races
            .SelectMany(race => race.Rows.Where(row => row.FastestLap.HasValue).Select(row => (row.PilotId, Time: row.FastestLap!.Value, RaceNumber: race.Number)))
            .OrderBy(x => x.Time)
            .Cast<(Guid, TimeSpan, int)?>()
            .FirstOrDefault();
        ClosestFinish = races
            .Where(race => race.WinningMargin.HasValue)
            .OrderBy(race => race.WinningMargin)
            .Select(race => (race, race.WinningMargin!.Value))
            .Cast<(RaceResultSummary, TimeSpan)?>()
            .FirstOrDefault();
    }

    public static RaceStatistics Calculate(IEnumerable<OpenPracticeRace> races)
    {
        List<RaceResultSummary> summaries = races
            .Where(race => race.Status == OpenPracticeRaceStatus.Finished)
            .OrderBy(race => race.StartUtcTime)
            .Select((race, index) => Summarise(index + 1, race))
            .ToList();

        return new RaceStatistics(summaries);
    }

    private static RaceResultSummary Summarise(int number, OpenPracticeRace race)
    {
        IReadOnlyList<OpenPracticeRacePilot> standings = race.GetStandings();
        TimeSpan? winnerTime = standings.FirstOrDefault()?.RaceTime;

        List<RaceResultRow> rows = new();
        for (int i = 0; i < standings.Count; i++)
        {
            OpenPracticeRacePilot pilot = standings[i];
            TimeSpan? previousTime = i > 0 ? standings[i - 1].RaceTime : null;
            bool hasGap = i > 0 && pilot.RaceTime.HasValue;

            rows.Add(new RaceResultRow(
                i + 1,
                pilot,
                GetHoleshotTime(race, pilot),
                pilot.Laps.Count == 0 ? null : pilot.Laps.Min(x => x.Duration),
                pilot.Laps.Count == 0 ? null : TimeSpan.FromTicks((long)pilot.Laps.Average(x => x.Duration.Ticks)),
                hasGap && winnerTime.HasValue ? pilot.RaceTime - winnerTime : null,
                hasGap && previousTime.HasValue ? pilot.RaceTime - previousTime : null));
        }

        return new RaceResultSummary(number, race, rows);
    }

    /// <summary>
    /// The software clock is used when it's consistent with the start, as it isn't affected by changes to the wall clock.
    /// </summary>
    private static TimeSpan? GetHoleshotTime(OpenPracticeRace race, OpenPracticeRacePilot pilot)
    {
        if (pilot.Holeshot == null)
        {
            return null;
        }
        long softwareMilliseconds = pilot.Holeshot.SoftwareTime - race.StartSoftwareTime;
        TimeSpan holeshot = softwareMilliseconds >= 0 ? TimeSpan.FromMilliseconds(softwareMilliseconds) : pilot.Holeshot.UtcTime - race.StartUtcTime;
        return holeshot < TimeSpan.Zero ? TimeSpan.Zero : holeshot;
    }
}
