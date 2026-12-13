
namespace NaeTime.Query.Abstractions.Models;

public record TuningProfileSummary(Guid Id, string Name, bool IsActive);

public record NaeTimeNodeTuningOverride(Guid TimerId, NaeTimeNodeTuningSettings Tuning);
public record NaeTimeNodeLaneTuningOverride(Guid TimerId, byte Lane, NaeTimeNodeLaneTuningSettings Tuning);
public record ImmersionRCLapRFLaneTuningOverride(Guid TimerId, byte Lane, ImmersionRCLapRFLaneTuningSettings Tuning);
public record NaeTimeNodePilotTuningOverride(Guid PilotId, NaeTimeNodeLaneTuningSettings Tuning);
public record ImmersionRCLapRFPilotTuningOverride(Guid PilotId, ImmersionRCLapRFLaneTuningSettings Tuning);
public record FPVGateLaneTuningOverride(Guid TimerId, byte Lane, FPVGateLaneTuningSettings Tuning);
public record FPVGatePilotTuningOverride(Guid PilotId, FPVGateLaneTuningSettings Tuning);

/// <summary>
/// A named set of timer tuning: defaults for each type of timer, then overrides for particular timers, timer lanes and pilots.
/// A value that isn't set at one level comes from the level below: pilot, then timer or timer lane, then the profile's defaults,
/// then the built-in defaults.
/// </summary>
public record TuningProfile(Guid Id, string Name, bool IsActive,
    NaeTimeNodeTuningSettings NaeTimeNodeDefaults, NaeTimeNodeLaneTuningSettings NaeTimeNodeLaneDefaults, ImmersionRCLapRFLaneTuningSettings ImmersionRCLapRFLaneDefaults,
    IReadOnlyList<NaeTimeNodeTuningOverride> NaeTimeNodeOverrides,
    IReadOnlyList<NaeTimeNodeLaneTuningOverride> NaeTimeNodeLaneOverrides,
    IReadOnlyList<ImmersionRCLapRFLaneTuningOverride> ImmersionRCLapRFLaneOverrides,
    IReadOnlyList<NaeTimeNodePilotTuningOverride> NaeTimeNodePilotOverrides,
    IReadOnlyList<ImmersionRCLapRFPilotTuningOverride> ImmersionRCLapRFPilotOverrides)
{
    public FPVGateLaneTuningSettings FPVGateLaneDefaults { get; init; } = FPVGateLaneTuningSettings.Empty;
    public IReadOnlyList<FPVGateLaneTuningOverride> FPVGateLaneOverrides { get; init; } = [];
    public IReadOnlyList<FPVGatePilotTuningOverride> FPVGatePilotOverrides { get; init; } = [];

    public FPVGateLaneTuningSettings? GetFPVGateLaneOverride(Guid timerId, byte lane)
        => FPVGateLaneOverrides.FirstOrDefault(x => x.TimerId == timerId && x.Lane == lane)?.Tuning;

    public FPVGateLaneTuningSettings? GetFPVGatePilotOverride(Guid pilotId)
        => FPVGatePilotOverrides.FirstOrDefault(x => x.PilotId == pilotId)?.Tuning;

    /// <summary>What an FPVGate lane is tuned to.</summary>
    /// <param name="pilotId">The pilot flying the lane, if any.</param>
    public ResolvedTuning<FPVGateLaneTuningSettings> ResolveFPVGateLane(Guid timerId, byte lane, Guid? pilotId)
    {
        FPVGateLaneTuningSettings? timer = GetFPVGateLaneOverride(timerId, lane);
        FPVGateLaneTuningSettings? pilot = pilotId.HasValue ? GetFPVGatePilotOverride(pilotId.Value) : null;

        FPVGateLaneTuningSettings value = FPVGateLaneDefaults.Over(FPVGateLaneTuningSettings.BuiltIn);
        if (timer != null)
        {
            value = timer.Over(value);
        }
        if (pilot != null)
        {
            value = pilot.Over(value);
        }
        return new(value, FPVGateLaneTuningSettings.BuiltIn, FPVGateLaneDefaults, timer, pilot);
    }

    public NaeTimeNodeTuningSettings? GetNaeTimeNodeOverride(Guid timerId)
        => NaeTimeNodeOverrides.FirstOrDefault(x => x.TimerId == timerId)?.Tuning;

    public NaeTimeNodeLaneTuningSettings? GetNaeTimeNodeLaneOverride(Guid timerId, byte lane)
        => NaeTimeNodeLaneOverrides.FirstOrDefault(x => x.TimerId == timerId && x.Lane == lane)?.Tuning;

    public ImmersionRCLapRFLaneTuningSettings? GetImmersionRCLapRFLaneOverride(Guid timerId, byte lane)
        => ImmersionRCLapRFLaneOverrides.FirstOrDefault(x => x.TimerId == timerId && x.Lane == lane)?.Tuning;

    public NaeTimeNodeLaneTuningSettings? GetNaeTimeNodePilotOverride(Guid pilotId)
        => NaeTimeNodePilotOverrides.FirstOrDefault(x => x.PilotId == pilotId)?.Tuning;

    public ImmersionRCLapRFLaneTuningSettings? GetImmersionRCLapRFPilotOverride(Guid pilotId)
        => ImmersionRCLapRFPilotOverrides.FirstOrDefault(x => x.PilotId == pilotId)?.Tuning;

    /// <summary>What a NaeTime node is tuned to as a whole.</summary>
    public ResolvedTuning<NaeTimeNodeTuningSettings> ResolveNaeTimeNode(Guid timerId)
    {
        NaeTimeNodeTuningSettings? timer = GetNaeTimeNodeOverride(timerId);
        NaeTimeNodeTuningSettings value = NaeTimeNodeDefaults.Over(NaeTimeNodeTuningSettings.BuiltIn);
        if (timer != null)
        {
            value = timer.Over(value);
        }
        return new(value, NaeTimeNodeTuningSettings.BuiltIn, NaeTimeNodeDefaults, timer, null);
    }

    /// <summary>What a NaeTime node lane is tuned to.</summary>
    /// <param name="pilotId">The pilot flying the lane, if any.</param>
    public ResolvedTuning<NaeTimeNodeLaneTuningSettings> ResolveNaeTimeNodeLane(Guid timerId, byte lane, Guid? pilotId)
    {
        NaeTimeNodeLaneTuningSettings? timer = GetNaeTimeNodeLaneOverride(timerId, lane);
        NaeTimeNodeLaneTuningSettings? pilot = pilotId.HasValue ? GetNaeTimeNodePilotOverride(pilotId.Value) : null;

        NaeTimeNodeLaneTuningSettings value = NaeTimeNodeLaneDefaults.Over(NaeTimeNodeLaneTuningSettings.BuiltIn);
        if (timer != null)
        {
            value = timer.Over(value);
        }
        if (pilot != null)
        {
            value = pilot.Over(value);
        }
        return new(value, NaeTimeNodeLaneTuningSettings.BuiltIn, NaeTimeNodeLaneDefaults, timer, pilot);
    }

    /// <summary>What an ImmersionRC LapRF lane is tuned to.</summary>
    /// <param name="pilotId">The pilot flying the lane, if any.</param>
    public ResolvedTuning<ImmersionRCLapRFLaneTuningSettings> ResolveImmersionRCLapRFLane(Guid timerId, byte lane, Guid? pilotId)
    {
        ImmersionRCLapRFLaneTuningSettings? timer = GetImmersionRCLapRFLaneOverride(timerId, lane);
        ImmersionRCLapRFLaneTuningSettings? pilot = pilotId.HasValue ? GetImmersionRCLapRFPilotOverride(pilotId.Value) : null;

        ImmersionRCLapRFLaneTuningSettings value = ImmersionRCLapRFLaneDefaults.Over(ImmersionRCLapRFLaneTuningSettings.BuiltIn);
        if (timer != null)
        {
            value = timer.Over(value);
        }
        if (pilot != null)
        {
            value = pilot.Over(value);
        }
        return new(value, ImmersionRCLapRFLaneTuningSettings.BuiltIn, ImmersionRCLapRFLaneDefaults, timer, pilot);
    }
}

/// <summary>Where a tuning value comes from, lowest first.</summary>
public enum TuningSource
{
    BuiltIn,
    ProfileDefault,
    /// <summary>The timer's or timer lane's override.</summary>
    Timer,
    Pilot,
}

/// <summary>Tuning worked out from a profile: the value of everything, and each level it was worked out from.</summary>
/// <param name="Value">Every value, from the highest level that sets it.</param>
/// <param name="Timer">The timer's or timer lane's override, if it has one.</param>
/// <param name="Pilot">The override for the pilot flying the lane, if there is one.</param>
public record ResolvedTuning<T>(T Value, T BuiltIn, T ProfileDefault, T? Timer, T? Pilot) where T : class
{
    /// <summary>The level a value comes from, given how to read it (e.g. <c>x => x.EntryPercent</c>).</summary>
    public TuningSource SourceOf(Func<T, object?> value)
    {
        if (Pilot != null && value(Pilot) != null)
        {
            return TuningSource.Pilot;
        }
        if (Timer != null && value(Timer) != null)
        {
            return TuningSource.Timer;
        }
        if (value(ProfileDefault) != null)
        {
            return TuningSource.ProfileDefault;
        }
        return TuningSource.BuiltIn;
    }
}
