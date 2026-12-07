using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Statistics;

/// <summary>
/// The fastest lap and fastest time through each split set by anyone in a session.
/// </summary>
public record SessionTimingBests(TimeSpan? BestLap, IReadOnlyDictionary<byte, TimeSpan> BestSplits)
{
    public static readonly SessionTimingBests Empty = new(null, new Dictionary<byte, TimeSpan>());

    public TimeSpan? GetBestSplit(byte splitNumber) => BestSplits.TryGetValue(splitNumber, out TimeSpan best) ? best : null;

    public static SessionTimingBests Calculate(SessionTimingInformation info)
    {
        TimeSpan? bestLap = info.PilotLapGroups.Values
            .SelectMany(groups => groups.SelectMany(group => group))
            .Select(lap => (TimeSpan?)lap.Duration)
            .Min();

        Dictionary<byte, TimeSpan> bestSplits = info.Moments.Values
            .SelectMany(moments => moments)
            .Where(x => x.Type == TimingMoment.TimingMomentType.SplitCompleted && x.Duration.HasValue && x.SplitNumber.HasValue)
            .GroupBy(x => x.SplitNumber!.Value)
            .ToDictionary(x => x.Key, x => x.Min(m => m.Duration!.Value));

        return new SessionTimingBests(bestLap, bestSplits);
    }
}

/// <summary>
/// Formula 1 style sector colouring: purple for the fastest of anyone in the session, green for the pilot's
/// personal best and orange for anything slower than the pilot's personal best.
/// </summary>
public enum TimingRank
{
    None,
    SessionBest,
    PersonalBest,
    Slower,
}

public static class TimingRanks
{
    public static TimingRank Rank(TimeSpan? value, TimeSpan? personalBest, TimeSpan? sessionBest)
    {
        if (!value.HasValue)
        {
            return TimingRank.None;
        }
        // The session bests can be fetched slightly before/after the pilot's timing, so anything at or under them counts.
        if (sessionBest.HasValue && value.Value <= sessionBest.Value)
        {
            return TimingRank.SessionBest;
        }
        if (!personalBest.HasValue || value.Value <= personalBest.Value)
        {
            return TimingRank.PersonalBest;
        }
        return TimingRank.Slower;
    }

    public static string CssClass(this TimingRank rank) => rank switch
    {
        TimingRank.SessionBest => "timing-session-best",
        TimingRank.PersonalBest => "timing-personal-best",
        _ => "timing-none",
    };
}
