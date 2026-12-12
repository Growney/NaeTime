using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Tuning.Tests;

public class TuningResolutionTests
{
    private static readonly Guid _timer = Guid.NewGuid();
    private static readonly Guid _otherTimer = Guid.NewGuid();
    private static readonly Guid _pilot = Guid.NewGuid();

    internal static TuningProfile Profile(
        NaeTimeNodeLaneTuningSettings? nodeLaneDefaults = null, ImmersionRCLapRFLaneTuningSettings? lapRFLaneDefaults = null, NaeTimeNodeTuningSettings? nodeDefaults = null,
        NaeTimeNodeLaneTuningOverride[]? nodeLanes = null, ImmersionRCLapRFLaneTuningOverride[]? lapRFLanes = null, NaeTimeNodeTuningOverride[]? nodes = null,
        NaeTimeNodePilotTuningOverride[]? nodePilots = null, ImmersionRCLapRFPilotTuningOverride[]? lapRFPilots = null, Guid? id = null)
        => new(id ?? Guid.NewGuid(), "Indoors", true, nodeDefaults ?? NaeTimeNodeTuningSettings.Empty, nodeLaneDefaults ?? NaeTimeNodeLaneTuningSettings.Empty,
            lapRFLaneDefaults ?? ImmersionRCLapRFLaneTuningSettings.Empty, nodes ?? [], nodeLanes ?? [], lapRFLanes ?? [], nodePilots ?? [], lapRFPilots ?? []);

    [Fact]
    public void An_empty_profile_tunes_to_the_built_in_defaults()
    {
        TuningProfile profile = Profile();

        ResolvedTuning<NaeTimeNodeLaneTuningSettings> lane = profile.ResolveNaeTimeNodeLane(_timer, 0, null);

        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn, lane.Value);
        Assert.Equal(TuningSource.BuiltIn, lane.SourceOf(x => x.EntryPercent));
        Assert.Equal(ImmersionRCLapRFLaneTuningSettings.BuiltIn, profile.ResolveImmersionRCLapRFLane(_timer, 0, null).Value);
        Assert.Equal(NaeTimeNodeTuningSettings.BuiltIn, profile.ResolveNaeTimeNode(_timer).Value);
    }

    [Fact]
    public void Each_value_comes_from_the_highest_level_that_sets_it()
    {
        TuningProfile profile = Profile(
            nodeLaneDefaults: new(EntryPercent: 60, ExitPercent: 30, AcceptPercent: 40),
            nodeLanes: [new(_timer, 3, new(ExitPercent: 35, MinimumPeakHeight: 7000))],
            nodePilots: [new(_pilot, new(MinimumPeakHeight: 9000, TimingPercent: 20))]);

        ResolvedTuning<NaeTimeNodeLaneTuningSettings> lane = profile.ResolveNaeTimeNodeLane(_timer, 3, _pilot);

        Assert.Equal((byte)60, lane.Value.EntryPercent);
        Assert.Equal(TuningSource.ProfileDefault, lane.SourceOf(x => x.EntryPercent));
        Assert.Equal((byte)35, lane.Value.ExitPercent);
        Assert.Equal(TuningSource.Timer, lane.SourceOf(x => x.ExitPercent));
        Assert.Equal((ushort)9000, lane.Value.MinimumPeakHeight);
        Assert.Equal(TuningSource.Pilot, lane.SourceOf(x => x.MinimumPeakHeight));
        Assert.Equal((byte)20, lane.Value.TimingPercent);
        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn.MergeMilliseconds, lane.Value.MergeMilliseconds);
        Assert.Equal(TuningSource.BuiltIn, lane.SourceOf(x => x.MergeMilliseconds));
        Assert.True(lane.Value.IsComplete);
    }

    [Fact]
    public void A_lane_override_only_applies_to_its_own_timer_and_lane()
    {
        TuningProfile profile = Profile(nodeLanes: [new(_timer, 3, new(MinimumPeakHeight: 7000))]);

        Assert.Equal((ushort)7000, profile.ResolveNaeTimeNodeLane(_timer, 3, null).Value.MinimumPeakHeight);
        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn.MinimumPeakHeight, profile.ResolveNaeTimeNodeLane(_timer, 2, null).Value.MinimumPeakHeight);
        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn.MinimumPeakHeight, profile.ResolveNaeTimeNodeLane(_otherTimer, 3, null).Value.MinimumPeakHeight);
    }

    [Fact]
    public void A_pilot_override_only_applies_when_that_pilot_is_on_the_lane()
    {
        TuningProfile profile = Profile(lapRFPilots: [new(_pilot, new(Gain: 40))]);

        Assert.Equal((ushort)40, profile.ResolveImmersionRCLapRFLane(_timer, 0, _pilot).Value.Gain);
        Assert.Equal(ImmersionRCLapRFLaneTuningSettings.BuiltIn.Gain, profile.ResolveImmersionRCLapRFLane(_timer, 0, null).Value.Gain);
        Assert.Equal(ImmersionRCLapRFLaneTuningSettings.BuiltIn.Gain, profile.ResolveImmersionRCLapRFLane(_timer, 0, Guid.NewGuid()).Value.Gain);
    }

    [Fact]
    public void A_timer_override_sets_the_whole_node()
    {
        TuningProfile profile = Profile(nodeDefaults: new(2), nodes: [new(_timer, new(1))]);

        Assert.Equal((byte)1, profile.ResolveNaeTimeNode(_timer).Value.AdcAttenuation);
        Assert.Equal((byte)2, profile.ResolveNaeTimeNode(_otherTimer).Value.AdcAttenuation);
    }

    [Fact]
    public void Changed_from_keeps_only_the_values_that_differ()
    {
        NaeTimeNodeLaneTuningSettings edited = NaeTimeNodeLaneTuningSettings.BuiltIn with { EntryPercent = 50, ExitThreshold = 1234 };

        NaeTimeNodeLaneTuningSettings changes = edited.ChangedFrom(NaeTimeNodeLaneTuningSettings.BuiltIn);

        Assert.Equal(new NaeTimeNodeLaneTuningSettings(EntryPercent: 50, ExitThreshold: 1234), changes);
        Assert.True(NaeTimeNodeLaneTuningSettings.BuiltIn.ChangedFrom(NaeTimeNodeLaneTuningSettings.BuiltIn).IsEmpty);
    }

    [Fact]
    public void Over_keeps_values_set_and_fills_the_rest_from_below()
    {
        NaeTimeNodeLaneTuningSettings merged = new NaeTimeNodeLaneTuningSettings(EntryPercent: 50).Over(new NaeTimeNodeLaneTuningSettings(EntryPercent: 60, ExitPercent: 30));

        Assert.Equal(new NaeTimeNodeLaneTuningSettings(EntryPercent: 50, ExitPercent: 30), merged);
    }

    [Fact]
    public void Validation_checks_only_the_values_that_are_set()
    {
        Assert.Null(new NodeLaneTuning().GetValidationError());
        Assert.Null(new NodeLaneTuning(EntryPercent: 1, ExitPercent: 99, AcceptPercent: 100, TimingPercent: 99, MinimumPeakHeight: 1, MergeMilliseconds: 2000).GetValidationError());
        Assert.NotNull(new NodeLaneTuning(EntryPercent: 0).GetValidationError());
        Assert.NotNull(new NodeLaneTuning(MergeMilliseconds: 2001).GetValidationError());
        Assert.NotNull(new NodeTuning(4).GetValidationError());
        Assert.NotNull(new LapRFLaneTuning(Threshold: -1).GetValidationError());
        Assert.NotNull(new LapRFLaneTuning(Threshold: float.NaN).GetValidationError());
    }

    /// <summary>The query side keeps its own copy of the node's defaults, so check it hasn't drifted from the command side's.</summary>
    [Fact]
    public void Built_in_node_lane_tuning_matches_the_node_defaults()
    {
        NaeTimeNodeDetectionSettings builtIn = NaeTimeNodeLaneTuningSettings.BuiltIn.ToDetectionSettings();
        NodeDetectionSettings node = NodeDetectionSettings.Default;

        Assert.Equal(new NaeTimeNodeDetectionSettings(node.IsAutomatic, node.EntryPercent, node.ExitPercent, node.AcceptPercent, node.TimingPercent, node.MinimumPeakHeight,
            node.PoweredMargin, node.FlyingMovement, node.MergeMilliseconds), builtIn);
    }
}
