using System.Reflection;
using EventDbLite.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions;
using NaeTime.Reactions;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Tuning.Tests;

/// <summary>An open practice session's lanes following the number of lanes its track's timers report.</summary>
public class OpenPracticeLaneCountTests
{
    private readonly Guid _gate = Guid.NewGuid();
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly Guid _trackId = Guid.NewGuid();

    private readonly EventStoreFixture _events = new();
    private readonly Fake<ISessionQueryHandler> _sessions;
    private readonly Fake<ITimingQueryHandler> _openPractice;
    private readonly Fake<ITrackQueryHandler> _tracks;
    private readonly Fake<IFPVGateCommandHandler> _gateCommands;
    private readonly OpenPracticeReactions _reactions;

    public OpenPracticeLaneCountTests()
    {
        (ISessionQueryHandler sessions, _sessions) = Fake<ISessionQueryHandler>.Create();
        (ITimingQueryHandler openPractice, _openPractice) = Fake<ITimingQueryHandler>.Create();
        (ITrackQueryHandler tracks, _tracks) = Fake<ITrackQueryHandler>.Create();
        (IHardwareQueryHandler hardware, _) = Fake<IHardwareQueryHandler>.Create();
        (INaeTimeNodeCommandHandler nodeCommands, _) = Fake<INaeTimeNodeCommandHandler>.Create();
        (IImmersionRCLapRFCommandHandler lapRFCommands, _) = Fake<IImmersionRCLapRFCommandHandler>.Create();
        (IFPVGateCommandHandler gateCommands, _gateCommands) = Fake<IFPVGateCommandHandler>.Create();

        _reactions = new OpenPracticeReactions(_events.Repository, lapRFCommands, nodeCommands, gateCommands, hardware, openPractice, tracks, sessions);

        QueryModels.Session session = new(_sessionId, "Practice", QueryModels.SessionType.OpenPractice, _trackId, true);
        _sessions.Returns<IEnumerable<QueryModels.Session>>(nameof(ISessionQueryHandler.GetAllSessions), [session]);
        _sessions.Returns<QueryModels.Session?>(nameof(ISessionQueryHandler.GetActiveSession), session);
    }

    /// <param name="gateLanes">The gate's lanes as the projections have them, which can be before the change.</param>
    private void SetTrack(byte gateLanes)
        => _tracks.Returns<QueryModels.Track?>(nameof(ITrackQueryHandler.GetTrack),
            new QueryModels.Track(_trackId, "Track", [new QueryModels.Detector(_gate, "Gate", QueryModels.DetectorType.FPVGateNetwork, gateLanes)], gateLanes));

    private async Task SetSessionLanes(byte count)
    {
        List<QueryModels.OpenPracticeLane> lanes = [];
        for (byte lane = 0; lane < count; lane++)
        {
            byte thisLane = lane;
            OpenPracticeSessionLane aggregate = _events.Repository.CreateNew<OpenPracticeSessionLane>(() => new OpenPracticeSessionLane(_sessionId, thisLane, 0, 5658 + thisLane));
            await _events.Repository.Save<OpenPracticeSessionLane, OpenPracticeSessionLane.LaneKey>(aggregate);
            lanes.Add(new QueryModels.OpenPracticeLane(lane, null, true, 0, 5658 + lane));
        }
        _openPractice.Returns<QueryModels.OpenPracticeSession?>(nameof(ITimingQueryHandler.GetByIdAsync),
            new QueryModels.OpenPracticeSession(_sessionId, "Practice", _trackId, true, null, null, [], lanes));
    }

    private Task Raise(object domainEvent)
    {
        MethodInfo when = typeof(OpenPracticeReactions).GetMethod("When", BindingFlags.NonPublic | BindingFlags.Instance, [domainEvent.GetType()])
            ?? throw new InvalidOperationException($"OpenPracticeReactions doesn't handle {domainEvent.GetType().Name}");
        return (Task)when.Invoke(_reactions, [domainEvent])!;
    }

    [Fact]
    public async Task A_timer_that_reports_more_lanes_adds_them_to_its_sessions_and_sets_them_up_on_it()
    {
        SetTrack(gateLanes: 1);
        await SetSessionLanes(1);

        await Raise(new FPVGateLaneCountChanged(_gate, 4));

        Assert.Equal([0, 1, 2, 3], _events.Events<OpenPracticeSessionLaneConfigured>().Select(x => (int)x.Lane));
        List<(byte Lane, bool IsEnabled, int Frequency)> setUp = _gateCommands.Calls.Where(x => x.Method == nameof(IFPVGateCommandHandler.SetupLaneForSession))
            .Select(x => ((byte)x.Arguments[1]!, (bool)x.Arguments[2]!, (int)x.Arguments[4]!)).ToList();
        Assert.Equal([(0, true, 5658), (1, true, 5695), (2, true, 5732), (3, true, 5769)], setUp);
    }

    [Fact]
    public async Task A_lane_count_that_changed_before_sessions_followed_it_is_caught_up_with_when_the_timer_connects()
    {
        // The gate already has 8 lanes, but the session was only given the 1 it was added with
        SetTrack(gateLanes: 8);
        await SetSessionLanes(1);

        await Raise(new TimerConnected(_gate));

        Assert.Equal(Enumerable.Range(0, 8), _events.Events<OpenPracticeSessionLaneConfigured>().Select(x => (int)x.Lane));
    }

    [Fact]
    public async Task A_timer_that_reports_fewer_lanes_disables_the_rest_in_its_sessions()
    {
        SetTrack(gateLanes: 4);
        await SetSessionLanes(4);

        await Raise(new FPVGateLaneCountChanged(_gate, 1));

        IReadOnlyList<OpenPracticeSessionLaneStatusSet> statuses = _events.Events<OpenPracticeSessionLaneStatusSet>();
        Assert.Equal([1, 2, 3], statuses.Select(x => (int)x.Lane));
        Assert.All(statuses, x => Assert.False(x.IsEnabled));
        Assert.Equal(4, _events.Events<OpenPracticeSessionLaneConfigured>().Count);
    }
}
