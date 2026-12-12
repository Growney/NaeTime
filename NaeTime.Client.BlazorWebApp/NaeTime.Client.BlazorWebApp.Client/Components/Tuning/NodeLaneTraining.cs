using System.Globalization;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Tuning;

/// <summary>The states a marshal puts a lane's drone in to train the lane, in order.</summary>
public enum TrainingStep
{
    /// <summary>The drone (or its video transmitter) off: RSSI with nothing on the channel.</summary>
    DroneOff,
    /// <summary>The drone on, away from the gate: about where the floor sits while it flies.</summary>
    DroneOn,
    /// <summary>The drone held where it flies through the gate: about how high a pass rises.</summary>
    OverGate,
}

public enum TrainingNoteLevel
{
    Info,
    Warning,
    /// <summary>The captures can't give a suggestion.</summary>
    Error,
}

public sealed record TrainingNote(TrainingNoteLevel Level, string Text);

/// <summary>The RSSI readings captured on one lane during a training step.</summary>
/// <param name="Level">The median reading.</param>
/// <param name="Noise">How far the readings were from <paramref name="Level"/> on average, which is how the node measures its noise.</param>
public sealed record TrainingMeasurement(int Count, float Level, float Noise, float Lowest, float Highest)
{
    /// <returns>Null if there are no readings.</returns>
    public static TrainingMeasurement? From(IReadOnlyCollection<float> readings)
    {
        if (readings.Count == 0)
        {
            return null;
        }
        float[] sorted = readings.Order().ToArray();
        int middle = sorted.Length / 2;
        float level = sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        float noise = sorted.Average(x => Math.Abs(x - level));
        return new(sorted.Length, level, noise, sorted[0], sorted[^1]);
    }
}

/// <summary>What training suggests for a lane.</summary>
/// <param name="Settings">The lane's settings with the ones training works out changed, or null if the captures can't give any.</param>
/// <param name="PassHeight">How far RSSI rose from the drone being on to it being held at the gate.</param>
public sealed record TrainingSuggestion(NaeTimeNodeLaneTuningSettings? Settings, float PassHeight, IReadOnlyList<TrainingNote> Notes);

/// <summary>
/// Suggests a NaeTime node lane's detection settings from RSSI captured with its drone off, on, and held at the gate (see
/// PeakDetector.h in the comms board firmware for how the node uses them). Only the settings that depend on RSSI levels are worked
/// out: the minimum peak height, the powered margin, and the manual entry and exit thresholds. The rest describe the shape of a
/// pass, which holding a drone still doesn't show, so they are kept.
/// </summary>
public static class NodeLaneTraining
{
    /// <summary>How long each step captures RSSI for.</summary>
    public static readonly TimeSpan CaptureDuration = TimeSpan.FromSeconds(3);

    /// <summary>Fewest readings a step needs (the node sends about 10 a second).</summary>
    public const int MinimumReadings = 10;

    // As the node (DETECTION_NOISE_FACTOR): a pass has to rise this many times the noise above the floor
    private const float NoiseFactor = 6;

    // A pass flown through the gate usually peaks lower than a drone held in it: it is moving, not always pointing the same way, and
    // not always as close to the antenna. So anything rising over half as high may be a pass. While the node is learning, this is
    // the height its entry level is set from; once it has seen passes it uses their height, so it only has to be low enough for the
    // first passes to be counted.
    private const float MinimumPeakFraction = 0.5f;

    // Manual thresholds: a pass starts half way from the floor to the held level, and ends half way from there back to the floor
    private const float ManualEntryFraction = 0.5f;
    private const float ManualExitFraction = 0.25f;

    // The drone counts as on once the floor is half way from the empty level to the drone-on level...
    private const float PoweredFraction = 0.5f;
    // ...and at least this many times the noise above empty, so jitter doesn't flick between empty and on
    private const float PoweredNoiseFactor = 3;

    // Readings this close to the top of the scale are probably clipped by the ADC
    private const float ClippingLevel = ushort.MaxValue * 0.97f;

    // Noise at the gate above this much of the pass height: the drone wasn't held still
    private const float UnsteadyFraction = 0.2f;

    // Another lane rising by more than this much of the pass height while the drone is at the gate is mentioned
    private const float CrosstalkFraction = 0.1f;

    /// <param name="current">The lane's settings now, every one of them set.</param>
    public static TrainingSuggestion Suggest(TrainingMeasurement off, TrainingMeasurement on, TrainingMeasurement gate, NaeTimeNodeLaneTuningSettings current)
    {
        List<TrainingNote> notes = new();
        float height = gate.Level - on.Level;
        float onRise = on.Level - off.Level;

        if (height <= Math.Max(1, NoiseFactor * on.Noise))
        {
            notes.Add(new(TrainingNoteLevel.Error,
                $"Holding the drone at the gate only raised RSSI by {Format(height)} from when it was on, too little for the timer to tell a pass from noise. " +
                "Check the drone's video transmitter is on this lane's channel and not in pit mode, and that the timer's antenna is at the gate, then capture again."));
            return new(null, height, notes);
        }

        if (gate.Highest >= ClippingLevel)
        {
            notes.Add(new(TrainingNoteLevel.Warning,
                $"RSSI reached the top of the timer's range at the gate ({Format(gate.Highest)}), so a pass's peak will be cut off and timed less accurately. " +
                "Raise the timer's ADC attenuation (unless it is already 11 dB), then train again."));
        }
        if (gate.Noise > UnsteadyFraction * height)
        {
            notes.Add(new(TrainingNoteLevel.Warning,
                $"RSSI moved around a lot while the drone was at the gate (±{Format(gate.Noise)}). Hold it still and capture that step again for a better suggestion."));
        }

        float poweredMargin = Math.Max(onRise * PoweredFraction, PoweredNoiseFactor * Math.Max(off.Noise, on.Noise));
        if (onRise <= 0)
        {
            notes.Add(new(TrainingNoteLevel.Warning,
                "RSSI was no higher with the drone on than with it off, so the timer won't be able to show when it's on. " +
                "Were the steps done in order, and is the drone's video transmitter on this lane's channel and out of pit mode?"));
        }
        else if (poweredMargin >= onRise)
        {
            notes.Add(new(TrainingNoteLevel.Warning,
                $"Turning the drone on only raised RSSI by {Format(onRise)}, too little to tell from noise, so the timer won't be able to show when it's on " +
                "(passes are still found). Is its video transmitter in pit mode?"));
        }
        else if (onRise > height)
        {
            notes.Add(new(TrainingNoteLevel.Warning,
                $"Turning the drone on raised RSSI more ({Format(onRise)}) than then holding it at the gate ({Format(height)}). " +
                "If it was near the gate when it was on, capture the drone on step again with it further away."));
        }

        NaeTimeNodeLaneTuningSettings settings = current with
        {
            MinimumPeakHeight = ToLevel(Math.Max(height * MinimumPeakFraction, NoiseFactor * on.Noise)),
            PoweredMargin = ToLevel(poweredMargin),
            EntryThreshold = ToLevel(on.Level + height * ManualEntryFraction),
            ExitThreshold = ToLevel(on.Level + height * ManualExitFraction),
        };
        return new(settings, height, notes);
    }

    /// <summary>
    /// Other lanes on the same timer whose RSSI rose a lot while the drone was held at <paramref name="lane"/>'s gate: they may count
    /// this drone's passes as their own unless their minimum peak height (or manual entry threshold) is above that rise.
    /// </summary>
    /// <param name="on">Each lane's RSSI while the drone was on.</param>
    /// <param name="gate">Each lane's RSSI while the drone was held at the gate.</param>
    public static IReadOnlyList<TrainingNote> Crosstalk(byte lane, IReadOnlyDictionary<byte, TrainingMeasurement> on, IReadOnlyDictionary<byte, TrainingMeasurement> gate)
    {
        if (!on.TryGetValue(lane, out TrainingMeasurement? laneOn) || !gate.TryGetValue(lane, out TrainingMeasurement? laneGate))
        {
            return [];
        }
        float height = laneGate.Level - laneOn.Level;
        if (height <= 0)
        {
            return [];
        }

        List<TrainingNote> notes = new();
        foreach ((byte otherLane, TrainingMeasurement otherGate) in gate.OrderBy(x => x.Key))
        {
            if (otherLane == lane || !on.TryGetValue(otherLane, out TrainingMeasurement? otherOn))
            {
                continue;
            }
            float rise = otherGate.Level - otherOn.Level;
            if (rise > CrosstalkFraction * height && rise > NoiseFactor * otherOn.Noise)
            {
                notes.Add(new(TrainingNoteLevel.Warning,
                    $"Lane {otherLane} also rose by {Format(rise)} ({rise / height:P0} of this lane's rise) while the drone was at the gate. " +
                    $"Unless lane {otherLane}'s minimum peak height is above that, it may count this drone's passes as its own."));
            }
        }
        return notes;
    }

    public static string Format(float value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static ushort ToLevel(float value) => (ushort)Math.Clamp(MathF.Round(value), 0, ushort.MaxValue);
}
