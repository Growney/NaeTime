using NaeTime.Command;
using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Projections;

namespace NaeTime.Tuning.Tests;

/// <summary>Tuning profiles through the command handler, aggregates and stored events, read back through the projection.</summary>
public class TuningCommandTests
{
    private readonly EventStoreFixture _events = new();
    private readonly TuningCommandHandler _handler;
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _timer = Guid.NewGuid();
    private readonly Guid _pilot = Guid.NewGuid();

    public TuningCommandTests()
    {
        _handler = new TuningCommandHandler(_events.Repository);
    }

    private TuningProfileProjection Projection() => _events.Project(new TuningProfileProjection());

    private TuningProfile Read(Guid id) => Projection().GetProfile(id) ?? throw new InvalidOperationException("Profile not found");

    [Fact]
    public async Task A_profile_is_read_back_with_everything_set_in_it()
    {
        await _handler.CreateProfile(_profileId, "  Indoors ");
        await _handler.SetNaeTimeNodeLaneDefaults(_profileId, new(EntryPercent: 60));
        await _handler.SetNaeTimeNodeDefaults(_profileId, new(2));
        await _handler.SetImmersionRCLapRFLaneDefaults(_profileId, new(Gain: 50));
        await _handler.SetNaeTimeNodeOverride(_profileId, _timer, new(1));
        await _handler.SetNaeTimeNodeLaneOverride(_profileId, _timer, 3, new(MinimumPeakHeight: 7000));
        await _handler.SetImmersionRCLapRFLaneOverride(_profileId, _timer, 2, new(Threshold: 900.5f));
        await _handler.SetNaeTimeNodePilotOverride(_profileId, _pilot, new(IsAutomatic: false, EntryThreshold: 20000));
        await _handler.SetImmersionRCLapRFPilotOverride(_profileId, _pilot, new(Gain: 45));

        TuningProfile profile = Read(_profileId);

        Assert.Equal("Indoors", profile.Name);
        Assert.False(profile.IsActive);
        Assert.Equal(new NaeTimeNodeLaneTuningSettings(EntryPercent: 60), profile.NaeTimeNodeLaneDefaults);
        Assert.Equal(new NaeTimeNodeTuningSettings(2), profile.NaeTimeNodeDefaults);
        Assert.Equal(new ImmersionRCLapRFLaneTuningSettings(Gain: 50), profile.ImmersionRCLapRFLaneDefaults);
        Assert.Equal(new NaeTimeNodeTuningSettings(1), profile.GetNaeTimeNodeOverride(_timer));
        Assert.Equal(new NaeTimeNodeLaneTuningSettings(MinimumPeakHeight: 7000), profile.GetNaeTimeNodeLaneOverride(_timer, 3));
        Assert.Equal(new ImmersionRCLapRFLaneTuningSettings(Threshold: 900.5f), profile.GetImmersionRCLapRFLaneOverride(_timer, 2));
        Assert.Equal(new NaeTimeNodeLaneTuningSettings(IsAutomatic: false, EntryThreshold: 20000), profile.GetNaeTimeNodePilotOverride(_pilot));
        Assert.Equal(new ImmersionRCLapRFLaneTuningSettings(Gain: 45), profile.GetImmersionRCLapRFPilotOverride(_pilot));

        ResolvedTuning<NaeTimeNodeLaneTuningSettings> lane = profile.ResolveNaeTimeNodeLane(_timer, 3, _pilot);
        Assert.Equal(false, lane.Value.IsAutomatic);
        Assert.Equal((byte)60, lane.Value.EntryPercent);
        Assert.Equal((ushort)7000, lane.Value.MinimumPeakHeight);
        Assert.Equal((ushort)20000, lane.Value.EntryThreshold);
    }

    [Fact]
    public async Task Clearing_an_override_removes_it()
    {
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.SetNaeTimeNodeLaneOverride(_profileId, _timer, 3, new(MinimumPeakHeight: 7000));
        await _handler.SetNaeTimeNodePilotOverride(_profileId, _pilot, new(EntryPercent: 50));

        await _handler.ClearNaeTimeNodeLaneOverride(_profileId, _timer, 3);
        // Setting nothing clears it too
        await _handler.SetNaeTimeNodePilotOverride(_profileId, _pilot, new NodeLaneTuning());

        TuningProfile profile = Read(_profileId);
        Assert.Null(profile.GetNaeTimeNodeLaneOverride(_timer, 3));
        Assert.Null(profile.GetNaeTimeNodePilotOverride(_pilot));
        Assert.Contains("TuningProfileNaeTimeNodeLaneOverrideCleared", _events.EventNames);
        Assert.Contains("TuningProfileNaeTimeNodePilotOverrideCleared", _events.EventNames);
    }

    [Fact]
    public async Task Setting_what_is_already_set_raises_nothing()
    {
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.SetNaeTimeNodeLaneOverride(_profileId, _timer, 3, new(MinimumPeakHeight: 7000));
        int count = _events.EventNames.Count;

        await _handler.SetNaeTimeNodeLaneOverride(_profileId, _timer, 3, new(MinimumPeakHeight: 7000));
        await _handler.ClearNaeTimeNodePilotOverride(_profileId, _pilot);
        await _handler.RenameProfile(_profileId, "Indoors");

        Assert.Equal(count, _events.EventNames.Count);
    }

    [Fact]
    public async Task A_copy_has_everything_the_original_has()
    {
        Guid copyId = Guid.NewGuid();
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.SetNaeTimeNodeLaneDefaults(_profileId, new(EntryPercent: 60));
        await _handler.SetNaeTimeNodeLaneOverride(_profileId, _timer, 3, new(MinimumPeakHeight: 7000));
        await _handler.SetImmersionRCLapRFPilotOverride(_profileId, _pilot, new(Gain: 45));

        await _handler.CopyProfile(_profileId, copyId, "Outdoors");

        TuningProfile original = Read(_profileId);
        TuningProfile copy = Read(copyId);
        Assert.Equal("Outdoors", copy.Name);
        Assert.Equal(original.NaeTimeNodeLaneDefaults, copy.NaeTimeNodeLaneDefaults);
        Assert.Equal(original.NaeTimeNodeLaneOverrides, copy.NaeTimeNodeLaneOverrides);
        Assert.Equal(original.ImmersionRCLapRFPilotOverrides, copy.ImmersionRCLapRFPilotOverrides);
    }

    [Fact]
    public async Task Activating_a_profile_replaces_the_active_one()
    {
        Guid outdoors = Guid.NewGuid();
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.CreateProfile(outdoors, "Outdoors");

        await _handler.ActivateProfile(_profileId);
        Assert.Equal(_profileId, Projection().GetActiveProfile()?.Id);

        await _handler.ActivateProfile(outdoors);
        TuningProfileProjection projection = Projection();
        Assert.Equal(outdoors, projection.GetActiveProfile()?.Id);
        Assert.Equal(["Indoors", "Outdoors"], projection.GetProfiles().Select(x => x.Name));
        Assert.Equal([false, true], projection.GetProfiles().Select(x => x.IsActive));
        Assert.Equal(["TuningProfileActivated", "TuningProfileDeactivated", "TuningProfileActivated"],
            _events.EventNames.Where(x => x.StartsWith("TuningProfileActivated") || x.StartsWith("TuningProfileDeactivated")));

        await _handler.DeactivateProfile();
        Assert.Null(Projection().GetActiveProfile());
    }

    [Fact]
    public async Task The_active_profile_can_not_be_deleted()
    {
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.ActivateProfile(_profileId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.DeleteProfile(_profileId));

        await _handler.DeactivateProfile();
        await _handler.DeleteProfile(_profileId);
        Assert.Null(Projection().GetProfile(_profileId));
    }

    [Fact]
    public async Task A_deleted_profile_can_not_be_changed_or_activated()
    {
        await _handler.CreateProfile(_profileId, "Indoors");
        await _handler.DeleteProfile(_profileId);

        await Assert.ThrowsAsync<ArgumentException>(() => _handler.SetNaeTimeNodeLaneDefaults(_profileId, new(EntryPercent: 60)));
        await Assert.ThrowsAsync<ArgumentException>(() => _handler.ActivateProfile(_profileId));
    }

    [Fact]
    public async Task Invalid_values_and_names_are_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _handler.CreateProfile(_profileId, " "));
        await _handler.CreateProfile(_profileId, "Indoors");

        await Assert.ThrowsAsync<ArgumentException>(() => _handler.SetNaeTimeNodeLaneDefaults(_profileId, new(EntryPercent: 100)));
        await Assert.ThrowsAsync<ArgumentException>(() => _handler.SetNaeTimeNodeOverride(_profileId, _timer, new(7)));
        Assert.Null(Read(_profileId).NaeTimeNodeLaneDefaults.EntryPercent);
    }
}
