using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Reactions;

namespace NaeTime.Tuning.Tests;

/// <summary>Applying the active tuning profile to the timers.</summary>
public class TuningReactionsTests
{
    private readonly Guid _trackTimer = Guid.NewGuid();
    private readonly Guid _otherTimer = Guid.NewGuid();
    private readonly Guid _lapRF = Guid.NewGuid();
    private readonly Guid _pilot = Guid.NewGuid();
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly Guid _trackId = Guid.NewGuid();

    private readonly Fake<ITuningQueryHandler> _tuning;
    private readonly Fake<IHardwareQueryHandler> _hardware;
    private readonly Fake<ISessionQueryHandler> _sessions;
    private readonly Fake<ITimingQueryHandler> _openPractice;
    private readonly Fake<ITrackQueryHandler> _tracks;
    private readonly Fake<INaeTimeNodeCommandHandler> _nodeCommands;
    private readonly Fake<IImmersionRCLapRFCommandHandler> _lapRFCommands;
    private readonly Fake<IFPVGateCommandHandler> _gateCommands;
    private readonly Guid _gate = Guid.NewGuid();
    private readonly TuningReactions _reactions;

    public TuningReactionsTests()
    {
        (ITuningQueryHandler tuning, _tuning) = Fake<ITuningQueryHandler>.Create();
        (IHardwareQueryHandler hardware, _hardware) = Fake<IHardwareQueryHandler>.Create();
        (ISessionQueryHandler sessions, _sessions) = Fake<ISessionQueryHandler>.Create();
        (ITimingQueryHandler openPractice, _openPractice) = Fake<ITimingQueryHandler>.Create();
        (ITrackQueryHandler tracks, _tracks) = Fake<ITrackQueryHandler>.Create();
        (INaeTimeNodeCommandHandler nodeCommands, _nodeCommands) = Fake<INaeTimeNodeCommandHandler>.Create();
        (IImmersionRCLapRFCommandHandler lapRFCommands, _lapRFCommands) = Fake<IImmersionRCLapRFCommandHandler>.Create();
        (IFPVGateCommandHandler gateCommands, _gateCommands) = Fake<IFPVGateCommandHandler>.Create();

        _reactions = new TuningReactions(NullLogger<TuningReactions>.Instance, tuning, hardware, sessions, openPractice, tracks, nodeCommands, lapRFCommands, gateCommands);

        // An active open practice session with the pilot on lane 0, on a track with one of the two nodes and the LapRF
        _sessions.Returns<Session?>(nameof(ISessionQueryHandler.GetActiveSession), new Session(_sessionId, "Practice", SessionType.OpenPractice, _trackId, true));
        _openPractice.Returns<OpenPracticeSession?>(nameof(ITimingQueryHandler.GetByIdAsync), new OpenPracticeSession(_sessionId, "Practice", _trackId, true, null, null, [_pilot],
            [new OpenPracticeLane(0, _pilot, true, null, 5658), new OpenPracticeLane(1, null, true, null, 5695)]));
        _tracks.Returns<Track?>(nameof(ITrackQueryHandler.GetTrack), new Track(_trackId, "Track", [new Detector(_trackTimer, "Gate", DetectorType.NaeTimeEthernet, 2), new Detector(_lapRF, "LapRF", DetectorType.EthernetLapRF8Channel, 1)], 2));
        SetNodes(Node(_trackTimer), Node(_otherTimer));
        SetLapRFs(new ImmersionRCLapRF(_lapRF, "LapRF", true, [LapRFLane(0, null, null)]));
        SetGates();
    }

    private static RequestableValue<T> Requested<T>(T value) => new(value, default, false);

    private static NaeTimeNodeLane NodeLane(byte lane, NaeTimeNodeLaneTuningSettings? requested = null)
        => new(lane, Requested<bool?>(true), Requested(requested?.EntryThreshold), Requested(requested?.ExitThreshold), Requested<byte?>(null), Requested<int?>(5658),
            Requested(requested?.ToDetectionSettings()), Requested<uint?>(null));

    private static NaeTimeNode Node(Guid id, byte? attenuation = null, params NaeTimeNodeLane[] lanes)
        => new(id, "Node", lanes.Length == 0 ? [NodeLane(0), NodeLane(1)] : lanes) { AdcAttenuation = Requested(attenuation) };

    private static ImmersionRCLapRFLane LapRFLane(byte lane, ushort? gain, float? threshold)
        => new(lane, Requested(true), Requested(gain), Requested(threshold), Requested<byte?>(null), Requested<int?>(5658));

    private void SetNodes(params NaeTimeNode[] nodes) => _hardware.Returns<IEnumerable<NaeTimeNode>>(nameof(IHardwareQueryHandler.GetAllNaeTimeNodes), nodes);
    private void SetLapRFs(params ImmersionRCLapRF[] lapRFs) => _hardware.Returns<IEnumerable<ImmersionRCLapRF>>(nameof(IHardwareQueryHandler.GetAllImmersionRCLapRFs), lapRFs);
    private void SetActive(TuningProfile? profile) => _tuning.Returns(nameof(ITuningQueryHandler.GetActiveProfile), profile);

    private static FPVGateLane GateLane(byte lane, byte? entry = null, byte? exit = null)
        => new(lane, Requested<bool?>(true), Requested(entry), Requested(exit), Requested<byte?>(null), Requested<int?>(5658));

    private void SetGates(params NetworkFPVGate[] gates) => _hardware.Returns<IEnumerable<NetworkFPVGate>>(nameof(IHardwareQueryHandler.GetAllFPVGates), gates);

    private IEnumerable<(byte Lane, GateLaneSettings Settings)> GateLaneSettings()
        => _gateCommands.Calls.Where(x => x.Method == nameof(IFPVGateCommandHandler.RequestLaneSettings)).Select(x => ((byte)x.Arguments[1]!, (GateLaneSettings)x.Arguments[2]!));

    private Task Raise(object domainEvent)
    {
        MethodInfo when = typeof(TuningReactions).GetMethod("When", BindingFlags.NonPublic | BindingFlags.Instance, [domainEvent.GetType()])
            ?? throw new InvalidOperationException($"TuningReactions doesn't handle {domainEvent.GetType().Name}");
        return (Task)when.Invoke(_reactions, [domainEvent])!;
    }

    private IEnumerable<object?[]> NodeCalls(string method, Guid timerId) => _nodeCommands.Calls.Where(x => x.Method == method && (Guid)x.Arguments[0]! == timerId).Select(x => x.Arguments);

    private IEnumerable<(byte Lane, NodeLaneSettings Settings)> NodeLaneSettings(Guid timerId)
        => NodeCalls(nameof(INaeTimeNodeCommandHandler.RequestLaneSettings), timerId).Select(x => ((byte)x[1]!, (NodeLaneSettings)x[2]!));

    private IEnumerable<(byte Lane, LapRFLaneSettings Settings)> LapRFLaneSettings()
        => _lapRFCommands.Calls.Where(x => x.Method == nameof(IImmersionRCLapRFCommandHandler.RequestLaneSettings)).Select(x => ((byte)x.Arguments[1]!, (LapRFLaneSettings)x.Arguments[2]!));

    [Fact]
    public async Task Activating_a_profile_tunes_every_lane_of_every_timer()
    {
        TuningProfile profile = TuningResolutionTests.Profile(nodeLaneDefaults: new(EntryPercent: 60), lapRFLaneDefaults: new(Gain: 50), nodeDefaults: new(2));
        SetActive(profile);

        await Raise(new TuningProfileActivated(profile.Id));

        foreach (Guid timer in new[] { _trackTimer, _otherTimer })
        {
            // One request per lane with everything for it
            Assert.Equal([(byte)0, (byte)1], NodeLaneSettings(timer).Select(x => x.Lane));
            Assert.All(NodeLaneSettings(timer), x =>
            {
                Assert.Equal((byte)60, x.Settings.Detection?.EntryPercent);
                Assert.NotNull(x.Settings.EntryThreshold);
                Assert.NotNull(x.Settings.ExitThreshold);
            });
            Assert.DoesNotContain(_nodeCommands.Calls, x => x.Method is nameof(INaeTimeNodeCommandHandler.RequestLaneDetection)
                or nameof(INaeTimeNodeCommandHandler.RequestLaneEntryThreshold) or nameof(INaeTimeNodeCommandHandler.RequestLaneExitThreshold));
            Assert.Equal((byte)2, (byte)NodeCalls(nameof(INaeTimeNodeCommandHandler.RequestAdcAttenuation), timer).Single()[1]!);
        }
        Assert.Equal(new LapRFLaneSettings(Gain: 50, Threshold: 800), Assert.Single(LapRFLaneSettings()).Settings);
    }

    [Fact]
    public async Task Only_values_that_differ_from_what_a_lane_was_asked_for_are_sent()
    {
        TuningProfile profile = TuningResolutionTests.Profile(nodeLaneDefaults: new(EntryPercent: 60), nodeDefaults: new(2));
        NaeTimeNodeLaneTuningSettings current = profile.ResolveNaeTimeNodeLane(_otherTimer, 0, null).Value;
        SetNodes(Node(_otherTimer, 2, NodeLane(0, current), NodeLane(1, current with { ExitThreshold = 100 })));
        SetLapRFs();
        SetActive(profile);

        await Raise(new TuningProfileActivated(profile.Id));

        (string Method, object?[] Arguments) call = Assert.Single(_nodeCommands.Calls, x => x.Method.StartsWith("Request"));
        Assert.Equal(nameof(INaeTimeNodeCommandHandler.RequestLaneSettings), call.Method);
        Assert.Equal((byte)1, call.Arguments[1]);
        Assert.Equal(new NodeLaneSettings(ExitThreshold: current.ExitThreshold), call.Arguments[2]);
    }

    [Fact]
    public async Task A_pilot_override_only_applies_on_the_timers_on_the_active_session_track()
    {
        TuningProfile profile = TuningResolutionTests.Profile(nodePilots: [new(_pilot, new(EntryPercent: 50))], lapRFPilots: [new(_pilot, new(Gain: 40))]);
        SetActive(profile);

        await Raise(new OpenPracticeSessionLanePilotSet(_sessionId, 0, _pilot));

        byte? EntryPercent(Guid timer, byte lane)
            => NodeLaneSettings(timer).Single(x => x.Lane == lane).Settings.Detection?.EntryPercent;

        Assert.Equal((byte)50, EntryPercent(_trackTimer, 0));
        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn.EntryPercent, EntryPercent(_trackTimer, 1));
        Assert.Equal(NaeTimeNodeLaneTuningSettings.BuiltIn.EntryPercent, EntryPercent(_otherTimer, 0));
        Assert.Contains(LapRFLaneSettings(), x => x.Settings.Gain == 40);
    }

    [Fact]
    public async Task Changes_to_a_profile_that_is_not_active_are_not_applied()
    {
        SetActive(TuningResolutionTests.Profile());

        await Raise(new TuningProfileNaeTimeNodeLaneDefaultsSet(Guid.NewGuid(), new NaeTimeNodeLaneTuning(null, 60, null, null, null, null, null, null, null, null, null)));

        Assert.Empty(_nodeCommands.Calls);
        Assert.Empty(_lapRFCommands.Calls);
    }

    [Fact]
    public async Task FPVGate_lanes_are_tuned_from_the_profile_and_only_with_what_differs()
    {
        TuningProfile profile = TuningResolutionTests.Profile() with { FPVGateLaneDefaults = new(EntryThreshold: 90) };
        // Lane 1 already has what the profile tunes it to
        SetGates(new NetworkFPVGate(_gate, "Gate", true, [GateLane(0), GateLane(1, 90, FPVGateLaneTuningSettings.BuiltIn.ExitThreshold)], "fpvgate.local", 80));
        SetActive(profile);

        await Raise(new TuningProfileActivated(profile.Id));

        (byte lane, GateLaneSettings settings) = Assert.Single(GateLaneSettings());
        Assert.Equal((byte)0, lane);
        Assert.Equal(new GateLaneSettings(EntryThreshold: 90, ExitThreshold: FPVGateLaneTuningSettings.BuiltIn.ExitThreshold), settings);
    }

    [Fact]
    public async Task An_FPVGate_pilot_override_applies_to_the_lane_they_fly_on_the_track()
    {
        _tracks.Returns<Track?>(nameof(ITrackQueryHandler.GetTrack), new Track(_trackId, "Track", [new Detector(_gate, "Gate", DetectorType.FPVGateNetwork, 2)], 2));
        SetGates(new NetworkFPVGate(_gate, "Gate", true, [GateLane(0), GateLane(1)], "fpvgate.local", 80));
        TuningProfile profile = TuningResolutionTests.Profile() with { FPVGatePilotOverrides = [new(_pilot, new(EntryThreshold: 120, ExitThreshold: 100))] };
        SetActive(profile);

        await Raise(new OpenPracticeSessionLanePilotSet(_sessionId, 0, _pilot));

        Assert.Equal(new GateLaneSettings(EntryThreshold: 120, ExitThreshold: 100), GateLaneSettings().Single(x => x.Lane == 0).Settings);
        Assert.Equal(new GateLaneSettings(EntryThreshold: FPVGateLaneTuningSettings.BuiltIn.EntryThreshold, ExitThreshold: FPVGateLaneTuningSettings.BuiltIn.ExitThreshold),
            GateLaneSettings().Single(x => x.Lane == 1).Settings);
    }

    [Fact]
    public async Task Nothing_is_tuned_without_an_active_profile()
    {
        SetActive(null);

        await Raise(new OpenPracticeSessionActivated(_sessionId));

        Assert.Empty(_nodeCommands.Calls);
        Assert.Empty(_lapRFCommands.Calls);
    }
}
