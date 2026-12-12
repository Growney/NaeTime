using System.Text.Json.Serialization;

namespace NaeTime.Query.Abstractions.Models;

/// <summary>What has arrived live since the last batch, each in the order it arrived. Sent a few times a second.</summary>
public sealed record RssiBatch(IReadOnlyList<RssiValue> Readings, IReadOnlyList<LaneDetectionStatus> Levels, IReadOnlyList<LanePeakDetected> Peaks);

/// <summary>
/// What a browser wants sent live: the RSSI readings from some lanes (or every lane) of every timer, and whether to send every lane's
/// pass detection levels and peaks.
/// </summary>
/// <param name="AllLanes">Readings from every lane.</param>
/// <param name="Lanes">The lanes to send readings from, when not <paramref name="AllLanes"/>.</param>
/// <param name="Detection">Every lane's pass detection levels and peaks.</param>
public sealed record RssiSubscription(bool AllLanes, IReadOnlyList<byte> Lanes, bool Detection)
{
    public static readonly RssiSubscription None = new(false, [], false);
    public static readonly RssiSubscription EveryLane = new(true, [], false);
    public static readonly RssiSubscription DetectionOnly = new(false, [], true);

    public static RssiSubscription Lane(byte lane, bool detection = false) => new(false, [lane], detection);

    [JsonIgnore]
    public bool IsEmpty => !AllLanes && Lanes.Count == 0 && !Detection;

    public bool IncludesReadings(byte lane) => AllLanes || Lanes.Contains(lane);

    /// <summary>Everything either wants.</summary>
    public RssiSubscription Union(RssiSubscription other)
        => new(AllLanes || other.AllLanes, Lanes.Union(other.Lanes).Order().ToArray(), Detection || other.Detection);

    // The lanes are compared by what's in them, so the same wants are equal however they were put together
    public bool Equals(RssiSubscription? other)
        => other is not null && AllLanes == other.AllLanes && Detection == other.Detection && Lanes.Order().SequenceEqual(other.Lanes.Order());

    public override int GetHashCode() => HashCode.Combine(AllLanes, Detection, Lanes.Count);
}
