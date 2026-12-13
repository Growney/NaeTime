using System.Reflection;
using EventDbLite.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using NaeTime.Command;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Hardware.FPVGate;
using NaeTime.Hardware.FPVGate.Abstractions;
using NaeTime.Hardware.FPVGate.Models;
using NaeTime.Hardware.FPVGate.Protocol;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using NaeTime.Query.Projections;
using NaeTime.Reactions;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Tuning.Tests;

/// <summary>The FPVGate timer: reading what its RotorHazard interface sends, and keeping its lanes set as they're asked to be.</summary>
public class FPVGateTests
{
    // As the multi-pilot (ESP32-C5) firmware sends them
    private const string MultiPilotInfo = """
        {"api":2,"version":"1.9.0-Multi-Alpha-5","board":"FPVGateC5MK","radio":2,"rssiMax":255,"rawMax":1023,
         "filter":{"kind":"shared-median","medianMs":12,"extraHostEma":false},"minMhz":5180,"maxMhz":5917,
         "nodes":[{"frequency":5658,"enter":72,"exit":68,"name":"A"},{"frequency":5695,"enter":80,"exit":70,"name":""},
                  {"frequency":0,"enter":72,"exit":68,"name":""},{"frequency":0,"enter":72,"exit":68,"name":""},
                  {"frequency":0,"enter":72,"exit":68,"name":""},{"frequency":0,"enter":72,"exit":68,"name":""},
                  {"frequency":0,"enter":72,"exit":68,"name":""},{"frequency":0,"enter":72,"exit":68,"name":""}],
         "us":123456789}
        """;

    private readonly EventStoreFixture _events = new();
    private readonly FPVGateCommandHandler _gates;
    private readonly Guid _gate = Guid.NewGuid();

    public FPVGateTests()
    {
        _gates = new FPVGateCommandHandler(_events.Repository);
    }

    #region Protocol

    [Fact]
    public void The_info_gives_the_firmware_frequency_range_and_every_node()
    {
        FPVGateInfo info = FPVGateMessages.ParseInfo(MultiPilotInfo);

        Assert.Equal(2, info.ApiVersion);
        Assert.Equal("1.9.0-Multi-Alpha-5", info.FirmwareVersion);
        Assert.Equal(5180, info.MinimumFrequencyInMHz);
        Assert.Equal(5917, info.MaximumFrequencyInMHz);
        Assert.Equal(8, info.Nodes.Count);
        Assert.Equal(new FPVGateNode(5695, 80, 70), info.Nodes[1]);
        Assert.True(info.CanTurnNodesOff);
    }

    [Fact]
    public void A_single_node_gate_without_a_range_uses_the_RX5808_range_and_can_not_turn_its_node_off()
    {
        FPVGateInfo info = FPVGateMessages.ParseInfo("""{"api":2,"version":"1.9.0","nodes":[{"frequency":5800,"enter":72,"exit":68}]}""");

        Assert.Equal(5645, info.MinimumFrequencyInMHz);
        Assert.Equal(5945, info.MaximumFrequencyInMHz);
        Assert.False(info.CanTurnNodesOff);
    }

    [Fact]
    public void A_pass_is_its_node_and_the_gate_time_of_its_peak()
    {
        FPVGatePass? pass = FPVGateMessages.ParsePass("""{"node":3,"us":98765432101,"peak":140,"rawPeak":561,"levelUs":98765432000}""");

        Assert.Equal(new FPVGatePass(3, 98765432101, 140), pass);
        Assert.Null(FPVGateMessages.ParsePass("""{"node":-1,"us":5}"""));
        Assert.Null(FPVGateMessages.ParsePass("""{"node":1}"""));
    }

    [Fact]
    public void Multi_pilot_readings_are_timed_at_the_middle_of_the_samples_at_their_peak()
    {
        // Node 0's peak was seen from 30 ms to 10 ms before the message; node 1 isn't being sampled (it's off)
        FPVGateRssi? rssi = FPVGateMessages.ParseRssi("""
            {"rssi":[120,0],"raw":[481,0],"us":1000000,"peakAge":[31000,11000,4000000000,4000000000],
             "levelPeakAge":[30000,10000,4000000000,4000000000],"in":1}
            """);

        Assert.NotNull(rssi);
        Assert.Equal([(byte)120, (byte)0], rssi.Levels);
        Assert.True(rssi.IsInside(0));
        Assert.False(rssi.IsInside(1));
        Assert.Equal(1_000_000UL - 20_000, rssi.ReadingTime(0));
        Assert.Equal(1_000_000UL, rssi.ReadingTime(1));
    }

    [Fact]
    public void Single_node_readings_are_not_timed_by_the_gate()
    {
        FPVGateRssi? rssi = FPVGateMessages.ParseRssi("""{"rssi":[97],"in":0}""");

        Assert.NotNull(rssi);
        Assert.Null(rssi.ReadingTime(0));
    }

    [Fact]
    public void Server_sent_events_are_put_back_together_from_their_lines()
    {
        ServerSentEventParser parser = new();
        List<ServerSentEvent> events = [];
        foreach (string line in new[] { ":ok", "retry: 1000", "", "id: 7", "event: rhPass", "data: {\"node\":0,", "data:\"us\":5}", "", "data: plain", "" })
        {
            if (parser.AddLine(line) is ServerSentEvent message)
            {
                events.Add(message);
            }
        }

        Assert.Equal([new ServerSentEvent("rhPass", "{\"node\":0,\n\"us\":5}"), new ServerSentEvent("message", "plain")], events);
    }

    #endregion

    #region Lanes

    [Fact]
    public async Task Registering_a_gate_creates_a_lane_for_each_node_and_more_are_added_if_it_reports_more()
    {
        await _gates.RegisterNetworkGate(_gate, "Gate", "FPVGate.local", 80, 1);

        FPVGateNetworkDeviceRegistered registered = Assert.Single(_events.Events<FPVGateNetworkDeviceRegistered>());
        Assert.Equal("fpvgate.local", registered.Host);
        Assert.Single(_events.Events<FPVGateLaneCreated>());

        await _gates.ConfirmLaneCount(_gate, 8);
        await _gates.ConfirmLaneCount(_gate, 8);

        Assert.Equal(8, _events.Events<FPVGateLaneCreated>().Count);
        Assert.Single(_events.Events<FPVGateLaneCountChanged>());
        QueryModels.Detector detector = Assert.Single(_events.Project(new DetectorProjection()).GetDetectors());
        Assert.Equal(QueryModels.DetectorType.FPVGateNetwork, detector.Type);
        Assert.Equal((byte)8, detector.SupportedLanes);
        Assert.Equal(8, _events.Project(new FPVGateProjection()).GetNetworkFPVGate(_gate)!.Lanes.Length);
    }

    private sealed class GateProjectionServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IFPVGateProjection) ? new FPVGateProjection() : null;
    }

    private sealed class PublishedEvents : IEventChannel
    {
        public List<object> Events { get; } = [];

        public ValueTask PublishAsync(Type eventType, object @event, CancellationToken cancellationToken = default)
        {
            Events.Add(@event);
            return ValueTask.CompletedTask;
        }

        public bool TryPublish(Type eventType, object @event)
        {
            Events.Add(@event);
            return true;
        }

        public IAsyncEnumerable<object> SubscribeAsync(Type eventType, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private async Task<PublishedEvents> React(object domainEvent)
    {
        PublishedEvents published = new();
        FPVGateLaneConnectorReactions reactions = new(published, _events.ProjectionProvider(new GateProjectionServices()));
        MethodInfo when = typeof(FPVGateLaneConnectorReactions).GetMethod("When", BindingFlags.NonPublic | BindingFlags.Instance, [domainEvent.GetType()])!;
        await (Task)when.Invoke(reactions, [domainEvent])!;
        return published;
    }

    [Fact]
    public async Task Only_the_settings_the_gate_does_not_have_are_sent_to_it()
    {
        await _gates.RegisterNetworkGate(_gate, "Gate", "fpvgate.local", 80, 1);
        await _gates.ConfirmLaneSettings(_gate, 0, new(true, new(1, 5658), 72, 68));
        await _gates.SetupLaneForSession(_gate, 0, true, 2, 5695);
        await _gates.RequestLaneEntryThreshold(_gate, 0, 72);

        PublishedEvents published = await React(_events.Events<FPVGateLaneSettingsRequested>()[^1]);

        FPVGateLaneSettingsChangeRequested change = Assert.IsType<FPVGateLaneSettingsChangeRequested>(Assert.Single(published.Events));
        Assert.Equal(new FPVGateLaneSettingsChangeRequested(_gate, 0, null, new TimerLaneFrequencyChange(2, 5695), null, null), change);
    }

    [Fact]
    public async Task A_gate_that_stores_a_different_level_is_a_mismatch_and_the_level_is_sent_again()
    {
        await _gates.RegisterNetworkGate(_gate, "Gate", "fpvgate.local", 80, 1);
        await _gates.RequestLaneSettings(_gate, 0, new(EntryThreshold: 90, ExitThreshold: 80));

        await _gates.ConfirmLaneSettings(_gate, 0, new(EntryThreshold: 72, ExitThreshold: 80));

        FPVGateLaneSettingsMismatch mismatch = Assert.Single(_events.Events<FPVGateLaneSettingsMismatch>());
        Assert.Single(_events.Events<TimerLaneMismatch>());
        PublishedEvents published = await React(mismatch);
        Assert.Equal(new FPVGateLaneSettingsChangeRequested(_gate, 0, null, null, 90, null), Assert.Single(published.Events));
    }

    [Fact]
    public async Task A_gate_whose_nodes_changed_while_connected_has_its_lanes_read_again()
    {
        await _gates.RegisterNetworkGate(_gate, "Gate", "fpvgate.local", 80, 1);

        await _gates.MarkConfigurationUnconfirmed(_gate);

        FPVGateConfigurationUnconfirmed unconfirmed = Assert.Single(_events.Events<FPVGateConfigurationUnconfirmed>());
        PublishedEvents published = await React(unconfirmed);
        Assert.Equal(new FPVGateLaneConfigurationResyncRequested(_gate), Assert.Single(published.Events));
    }

    #endregion

    #region Setting the gate

    /// <summary>A gate's RotorHazard interface, as the firmware stores node settings.</summary>
    private sealed class SimulatedGate(FPVGateInfo info) : IFPVGateConnection
    {
        private readonly bool[] _disabled = new bool[256];

        public List<(byte Lane, int? Frequency, byte? Entry, byte? Exit)> Sent { get; } = [];

        public bool IsConnected => true;

        public FPVGateInfo? Info { get; private set; } = info;

        public Task<FPVGateInfo?> ReadInfoAsync(CancellationToken token = default) => Task.FromResult(Info);

        public Task<FPVGateNode?> SetNodeAsync(byte lane, int? frequencyInMHz, byte? entryThreshold, byte? exitThreshold, CancellationToken token = default)
        {
            Sent.Add((lane, frequencyInMHz, entryThreshold, exitThreshold));
            FPVGateNode node = Info!.Nodes[lane];
            int frequency = node.FrequencyInMHz;
            if (frequencyInMHz is int asked)
            {
                // The multi-pilot gate turns a node off at 0 or out of range; the RX5808 gate ignores 0
                frequency = Info.CanTurnNodesOff ? (Info.IsInRange(asked) ? asked : 0) : (asked == 0 ? frequency : asked);
            }
            FPVGateNode stored = new(frequency, entryThreshold ?? node.EntryThreshold, exitThreshold ?? node.ExitThreshold);
            Info = Info.WithNode(lane, stored);
            return Task.FromResult<FPVGateNode?>(stored);
        }

        public void SetLaneEnabled(byte lane, bool isEnabled) => _disabled[lane] = !isEnabled;

        public bool IsLaneEnabled(byte lane) => !_disabled[lane];

        public Task Start() => Task.CompletedTask;

        public Task Stop() => Task.CompletedTask;
    }

    private sealed class SingleConnection(Guid timerId, IFPVGateConnection connection) : IFPVGateConnectionProvider
    {
        public IFPVGateConnection? GetConnection(Guid id) => id == timerId ? connection : null;
        public void SetConnection(Guid id, IFPVGateConnection value) => throw new NotSupportedException();
        public void RemoveConnection(Guid id) => throw new NotSupportedException();
    }

    private static DesiredLane Lane(byte lane) => new(lane);

    private static (byte Lane, int? Frequency, byte? Entry, byte? Exit) Sent(byte lane, int? frequency, byte? entry, byte? exit) => (lane, frequency, entry, exit);

    /// <summary>What a lane is asked to have, as the projection has it.</summary>
    private sealed record DesiredLane(byte LaneId, bool? IsEnabled = null, byte? BandId = null, int? Frequency = null)
    {
        public QueryModels.FPVGateLane Build() => new(LaneId, new(IsEnabled, null, false), new(null, null, false), new(null, null, false), new(BandId, null, false), new(Frequency, null, false));
    }

    private static FPVGateInfo MultiPilotGate() => FPVGateMessages.ParseInfo(MultiPilotInfo);

    private static FPVGateInfo SingleNodeGate() => new(2, "1.9.0", 5645, 5945, [new FPVGateNode(5800, 72, 68)]);

    private (FPVGateLaneSettingsBackgroundService Service, Fake<IFPVGateCommandHandler> Commands) SettingsService(SimulatedGate gate, QueryModels.FPVGateLane? desired = null)
    {
        (IFPVGateCommandHandler commands, Fake<IFPVGateCommandHandler> fakeCommands) = Fake<IFPVGateCommandHandler>.Create();
        (IHardwareQueryHandler hardware, Fake<IHardwareQueryHandler> fakeHardware) = Fake<IHardwareQueryHandler>.Create();
        fakeHardware.Returns(nameof(IHardwareQueryHandler.GetFPVGateLane), desired);
        (IEventChannel channel, _) = Fake<IEventChannel>.Create();
        return (new FPVGateLaneSettingsBackgroundService(NullLogger<FPVGateLaneSettingsBackgroundService>.Instance, channel, new SingleConnection(_gate, gate), commands, hardware), fakeCommands);
    }

    private static GateLaneSettings? Confirmed(Fake<IFPVGateCommandHandler> commands)
        => (GateLaneSettings?)commands.Calls.SingleOrDefault(x => x.Method == nameof(IFPVGateCommandHandler.ConfirmLaneSettings)).Arguments?[2];

    private static (GateLaneSettings Settings, string Reason)? Failed(Fake<IFPVGateCommandHandler> commands)
    {
        object?[]? arguments = commands.Calls.SingleOrDefault(x => x.Method == nameof(IFPVGateCommandHandler.FailLaneSettings)).Arguments;
        return arguments is null ? null : ((GateLaneSettings)arguments[2]!, (string)arguments[3]!);
    }

    [Fact]
    public async Task Disabling_a_multi_pilot_gate_lane_turns_its_node_off_and_keeps_its_frequency_for_later()
    {
        SimulatedGate gate = new(MultiPilotGate());
        (FPVGateLaneSettingsBackgroundService service, Fake<IFPVGateCommandHandler> commands) = SettingsService(gate, (Lane(1) with { IsEnabled = false, BandId = 1, Frequency = 5732 }).Build());

        await service.HandleRequest(new FPVGateLaneSettingsChangeRequested(_gate, 1, false, new(1, 5732), null, null));

        Assert.Equal(Sent(1, 0, null, null), Assert.Single(gate.Sent));
        Assert.False(gate.IsLaneEnabled(1));
        Assert.Equal(new GateLaneSettings(false, new LaneFrequency(1, 5732)), Confirmed(commands));
        Assert.Null(Failed(commands));
    }

    [Fact]
    public async Task Enabling_a_lane_tunes_its_node_to_the_frequency_it_is_asked_to_have()
    {
        SimulatedGate gate = new(MultiPilotGate());
        gate.SetLaneEnabled(2, false);
        (FPVGateLaneSettingsBackgroundService service, Fake<IFPVGateCommandHandler> commands) = SettingsService(gate, (Lane(2) with { IsEnabled = true, BandId = 1, Frequency = 5769 }).Build());

        // The frequency was confirmed (kept) while the lane was disabled, so only the status changes
        await service.HandleRequest(new FPVGateLaneSettingsChangeRequested(_gate, 2, true, null, null, null));

        Assert.Equal(Sent(2, 5769, null, null), Assert.Single(gate.Sent));
        Assert.True(gate.IsLaneEnabled(2));
        Assert.Equal(new GateLaneSettings(IsEnabled: true), Confirmed(commands));
    }

    [Fact]
    public async Task A_single_node_gate_can_not_turn_its_node_off_so_a_disabled_lane_is_only_ignored()
    {
        SimulatedGate gate = new(SingleNodeGate());
        (FPVGateLaneSettingsBackgroundService service, Fake<IFPVGateCommandHandler> commands) = SettingsService(gate, (Lane(0) with { IsEnabled = false, Frequency = 5658 }).Build());

        await service.HandleRequest(new FPVGateLaneSettingsChangeRequested(_gate, 0, false, new(null, 5658), null, null));

        Assert.Equal(Sent(0, 5658, null, null), Assert.Single(gate.Sent));
        Assert.False(gate.IsLaneEnabled(0));
        Assert.Equal(new GateLaneSettings(false, new LaneFrequency(null, 5658)), Confirmed(commands));
    }

    [Fact]
    public async Task A_frequency_the_gate_can_not_tune_to_is_failed_without_being_sent()
    {
        SimulatedGate gate = new(SingleNodeGate());
        (FPVGateLaneSettingsBackgroundService service, Fake<IFPVGateCommandHandler> commands) = SettingsService(gate, (Lane(0) with { IsEnabled = true, Frequency = 5362 }).Build());

        await service.HandleRequest(new FPVGateLaneSettingsChangeRequested(_gate, 0, null, new(null, 5362), 90, null));

        Assert.Equal(Sent(0, null, 90, null), Assert.Single(gate.Sent));
        Assert.Equal(new GateLaneSettings(EntryThreshold: 90), Confirmed(commands));
        (GateLaneSettings failed, string reason) = Failed(commands)!.Value;
        Assert.Equal(new GateLaneSettings(Frequency: new LaneFrequency(null, 5362)), failed);
        Assert.Contains("5645-5945", reason);
    }

    [Fact]
    public async Task A_lane_the_gate_has_no_node_for_is_failed()
    {
        SimulatedGate gate = new(SingleNodeGate());
        (FPVGateLaneSettingsBackgroundService service, Fake<IFPVGateCommandHandler> commands) = SettingsService(gate);

        await service.HandleRequest(new FPVGateLaneSettingsChangeRequested(_gate, 3, true, new(null, 5658), null, null));

        Assert.Empty(gate.Sent);
        Assert.NotNull(Failed(commands));
    }

    [Fact]
    public async Task Reconnecting_confirms_what_the_gate_has_with_a_node_that_is_off_as_a_disabled_lane()
    {
        SimulatedGate gate = new(MultiPilotGate());
        (IFPVGateCommandHandler commands, Fake<IFPVGateCommandHandler> fakeCommands) = Fake<IFPVGateCommandHandler>.Create();
        (IHardwareQueryHandler hardware, Fake<IHardwareQueryHandler> fakeHardware) = Fake<IHardwareQueryHandler>.Create();
        // Every lane is asked to be disabled at 5732 MHz, band 1, other than as the gate has them
        fakeHardware.Returns(nameof(IHardwareQueryHandler.GetFPVGateLane), (Lane(0) with { IsEnabled = false, BandId = 1, Frequency = 5732 }).Build());
        (IEventChannel channel, _) = Fake<IEventChannel>.Create();
        FPVGateLaneConfigurationResyncBackgroundService service = new(NullLogger<FPVGateLaneConfigurationResyncBackgroundService>.Instance, channel, new SingleConnection(_gate, gate), commands, hardware);

        await service.HandleResync(_gate);

        Assert.Equal((byte)8, (byte)fakeCommands.Calls.Single(x => x.Method == nameof(IFPVGateCommandHandler.ConfirmLaneCount)).Arguments[1]!);
        List<(byte Lane, GateLaneSettings Settings)> confirmed = fakeCommands.Calls.Where(x => x.Method == nameof(IFPVGateCommandHandler.ConfirmLaneSettings))
            .Select(x => ((byte)x.Arguments[1]!, (GateLaneSettings)x.Arguments[2]!)).ToList();
        Assert.Equal(8, confirmed.Count);
        Assert.Equal(new GateLaneSettings(true, new LaneFrequency(null, 5695), 80, 70), confirmed[1].Settings);
        Assert.Equal(new GateLaneSettings(false, new LaneFrequency(1, 5732), 72, 68), confirmed[2].Settings);
        Assert.False(gate.IsLaneEnabled(2));
    }

    #endregion

    #region Tuning

    [Fact]
    public async Task An_exit_level_at_or_above_the_entry_level_is_refused()
    {
        TuningCommandHandler tuning = new(_events.Repository);
        Guid profile = Guid.NewGuid();
        await tuning.CreateProfile(profile, "Indoors");

        await Assert.ThrowsAsync<ArgumentException>(() => tuning.SetFPVGateLaneDefaults(profile, new GateLaneTuning(EntryThreshold: 70, ExitThreshold: 70)));
        await tuning.SetFPVGateLaneDefaults(profile, new GateLaneTuning(ExitThreshold: 90));

        Assert.Equal(new FPVGateLaneTuning(null, 90), Assert.Single(_events.Events<TuningProfileFPVGateLaneDefaultsSet>()).Tuning);
    }

    [Fact]
    public async Task Copying_a_profile_copies_its_FPVGate_tuning()
    {
        TuningCommandHandler tuning = new(_events.Repository);
        Guid source = Guid.NewGuid();
        Guid copy = Guid.NewGuid();
        Guid pilot = Guid.NewGuid();
        await tuning.CreateProfile(source, "Indoors");
        await tuning.SetFPVGateLaneDefaults(source, new GateLaneTuning(EntryThreshold: 100));
        await tuning.SetFPVGateLaneOverride(source, _gate, 2, new GateLaneTuning(ExitThreshold: 60));
        await tuning.SetFPVGatePilotOverride(source, pilot, new GateLaneTuning(EntryThreshold: 130, ExitThreshold: 110));

        await tuning.CopyProfile(source, copy, "Outdoors");

        QueryModels.TuningProfile copied = _events.Project(new TuningProfileProjection()).GetProfile(copy)!;
        Assert.Equal(new QueryModels.FPVGateLaneTuningSettings(100, null), copied.FPVGateLaneDefaults);
        Assert.Equal(new QueryModels.FPVGateLaneTuningSettings(null, 60), copied.GetFPVGateLaneOverride(_gate, 2));
        Assert.Equal(new QueryModels.FPVGateLaneTuningSettings(130, 110), copied.ResolveFPVGateLane(_gate, 2, pilot).Value);
        Assert.Equal(new QueryModels.FPVGateLaneTuningSettings(100, 60), copied.ResolveFPVGateLane(_gate, 2, null).Value);
    }

    #endregion
}
