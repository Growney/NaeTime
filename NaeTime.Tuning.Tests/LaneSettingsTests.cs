using EventDbLite.Abstractions;
using NaeTime.Command;
using NaeTime.Command.Abstractions;
using NaeTime.Events.Domain;
using NaeTime.Events.Integration;
using NaeTime.Events.Integration.Abstractions;
using NaeTime.Query.Abstractions.Projections;
using NaeTime.Query.Projections;
using NaeTime.Reactions;
using System.Reflection;

namespace NaeTime.Tuning.Tests;

/// <summary>
/// A lane's settings are asked for, confirmed and sent to the timer together: each change is one event carrying all of them.
/// </summary>
public class LaneSettingsTests
{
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

    private sealed class NodeProjectionServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(INaeTimeNodeProjection) ? new NaeTimeNodeProjection() : null;
    }

    private static readonly NodeDetectionSettings _detection = NodeDetectionSettings.Default with { EntryPercent = 70 };

    private readonly EventStoreFixture _events = new();
    private readonly NaeTimeNodeCommandHandler _node;
    private readonly ImmersionRCLapRFCommandHandler _lapRF;
    private readonly Guid _timer = Guid.NewGuid();

    public LaneSettingsTests()
    {
        _node = new NaeTimeNodeCommandHandler(_events.Repository);
        _lapRF = new ImmersionRCLapRFCommandHandler(_events.Repository);
    }

    private Task RegisterNode() => _node.RegisterNetworkNode(_timer, "Node", "localhost", 80, 1);

    private NaeTimeNodeLaneSettingsRequested LastRequest() => _events.Events<NaeTimeNodeLaneSettingsRequested>()[^1];
    private NaeTimeNodeLaneSettingsConfirmed LastConfirmation() => _events.Events<NaeTimeNodeLaneSettingsConfirmed>()[^1];

    [Fact]
    public async Task Several_settings_asked_for_together_are_one_event()
    {
        await RegisterNode();

        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100, Detection: _detection));

        NaeTimeNodeLaneSettingsRequested requested = Assert.Single(_events.Events<NaeTimeNodeLaneSettingsRequested>());
        Assert.Equal((ushort)1200, requested.Settings.EntryThreshold);
        Assert.Equal((ushort)1100, requested.Settings.ExitThreshold);
        Assert.Equal((byte)70, requested.Settings.Detection?.EntryPercent);
        Assert.Empty(_events.Events<TimerLaneConfirmed>());
    }

    [Fact]
    public async Task Changing_one_setting_keeps_the_others_in_the_event()
    {
        await RegisterNode();
        await _node.SetupLaneForSession(_timer, 0, true, 1, 5658);
        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100));

        await _node.RequestLaneEntryThreshold(_timer, 0, 1300);

        Assert.Equal(new NaeTimeNodeLaneSettings(true, new TimerLaneFrequency(1, 5658), 1300, 1100, null, null), LastRequest().Settings);
    }

    [Fact]
    public async Task Settings_that_failed_are_still_in_the_next_request_rather_than_what_the_node_has()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(true, new(1, 5658), 1000, 900, 0, NodeDetectionSettings.Default));
        await _node.RequestLaneSettings(_timer, 0, new(true, new(2, 5695), 1200, 1100, 0xFF0000, _detection));
        await _node.FailLaneSettings(_timer, 0, new(true, new(2, 5695), 1200, 1100, 0xFF0000, _detection), "Connection is not established");

        await _node.RequestLaneEntryThreshold(_timer, 0, 1300);

        Assert.Equal(new NaeTimeNodeLaneSettings(true, new TimerLaneFrequency(2, 5695), 1300, 1100, 0xFF0000,
            new(_detection.IsAutomatic, _detection.EntryPercent, _detection.ExitPercent, _detection.AcceptPercent, _detection.TimingPercent,
                _detection.MinimumPeakHeight, _detection.PoweredMargin, _detection.FlyingMovement, _detection.MergeMilliseconds)), LastRequest().Settings);
    }

    [Fact]
    public async Task Confirming_one_setting_keeps_the_others_confirmed_before()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(true, new(1, 5658), 1200, 1100, 0xFF0000, _detection));

        await _node.ConfirmLaneSettings(_timer, 0, new(ExitThreshold: 1000));

        Assert.Equal((ushort)1200, LastConfirmation().Settings.EntryThreshold);
        Assert.Equal((ushort)1000, LastConfirmation().Settings.ExitThreshold);
        Assert.Equal((uint)0xFF0000, LastConfirmation().Settings.PassColour);
    }

    [Fact]
    public async Task A_lane_is_confirmed_once_everything_asked_for_is_and_a_part_confirmed_is_not_a_mismatch()
    {
        await RegisterNode();
        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100));

        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 1200));
        Assert.Empty(_events.Events<NaeTimeNodeLaneSettingsMismatch>());
        Assert.Empty(_events.Events<TimerLaneConfirmed>());

        await _node.ConfirmLaneSettings(_timer, 0, new(ExitThreshold: 1100));
        Assert.Single(_events.Events<TimerLaneConfirmed>());
    }

    [Fact]
    public async Task A_setting_confirmed_differently_from_how_it_was_asked_for_is_a_mismatch()
    {
        await RegisterNode();
        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100));

        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 900, ExitThreshold: 1100));

        NaeTimeNodeLaneSettingsMismatch mismatch = Assert.Single(_events.Events<NaeTimeNodeLaneSettingsMismatch>());
        Assert.Equal((ushort)1200, mismatch.Desired.EntryThreshold);
        Assert.Equal((ushort)900, mismatch.Actual.EntryThreshold);
        Assert.Single(_events.Events<TimerLaneMismatch>());
    }

    [Fact]
    public async Task Asking_for_what_the_lane_already_has_confirms_it()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 1200));

        await _node.RequestLaneEntryThreshold(_timer, 0, 1200);

        Assert.Empty(_events.Events<TimerLanePending>());
        Assert.Single(_events.Events<TimerLaneConfirmed>());
    }

    [Fact]
    public async Task LapRF_settings_asked_for_separately_build_on_each_other()
    {
        await _lapRF.RegisterNetworkLapRF8Channel(_timer, "LapRF", System.Net.IPAddress.Loopback, 5403);
        await _lapRF.RequestLaneSettings(_timer, 0, new(Gain: 50, Threshold: 800));

        await _lapRF.RequestLaneGain(_timer, 0, 40);

        Assert.Equal(new ImmersionRCLapRFLaneSettings(null, null, 40, 800), _events.Events<ImmersionRCLapRFLaneSettingsRequested>()[^1].Settings);
    }

    private async Task<PublishedEvents> React(object domainEvent)
    {
        PublishedEvents published = new();
        NaeTimeNodeLaneConnectorReactions reactions = new(published, _events.ProjectionProvider(new NodeProjectionServices()));
        MethodInfo when = typeof(NaeTimeNodeLaneConnectorReactions).GetMethod("When", BindingFlags.NonPublic | BindingFlags.Instance, [domainEvent.GetType()])!;
        await (Task)when.Invoke(reactions, [domainEvent])!;
        return published;
    }

    [Fact]
    public async Task Only_the_settings_the_node_does_not_have_are_sent_to_it_together()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100));
        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1000, Detection: _detection));

        PublishedEvents published = await React(LastRequest());

        NaeTimeNodeLaneSettingsChangeRequested change = Assert.IsType<NaeTimeNodeLaneSettingsChangeRequested>(Assert.Single(published.Events));
        Assert.Null(change.EntryThreshold);
        Assert.Equal((ushort)1000, change.ExitThreshold);
        Assert.Equal((byte)70, change.Detection?.EntryPercent);
    }

    [Fact]
    public async Task Settings_that_failed_are_sent_again_with_the_next_change()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(true, new(1, 5658), 1000, 900, 0, NodeDetectionSettings.Default));
        await _node.RequestLaneSettings(_timer, 0, new(Frequency: new(2, 5695), ExitThreshold: 1100, Detection: _detection));
        await _node.FailLaneSettings(_timer, 0, new(Frequency: new(2, 5695), ExitThreshold: 1100, Detection: _detection), "Connection is not established");

        await _node.RequestLaneEntryThreshold(_timer, 0, 1300);
        PublishedEvents published = await React(LastRequest());

        NaeTimeNodeLaneSettingsChangeRequested change = Assert.IsType<NaeTimeNodeLaneSettingsChangeRequested>(Assert.Single(published.Events));
        Assert.Equal(new TimerLaneFrequencyChange(2, 5695), change.Frequency);
        Assert.Equal((ushort)1300, change.EntryThreshold);
        Assert.Equal((ushort)1100, change.ExitThreshold);
        Assert.Equal((byte)70, change.Detection?.EntryPercent);
        // The node already has these
        Assert.Null(change.IsEnabled);
        Assert.Null(change.PassColour);
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_node_has_everything_asked_for()
    {
        await RegisterNode();
        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 1200));
        await _node.RequestLaneEntryThreshold(_timer, 0, 1200);

        PublishedEvents published = await React(LastRequest());

        Assert.Empty(published.Events);
    }

    [Fact]
    public async Task A_mismatch_sends_what_the_node_has_wrong_again()
    {
        await RegisterNode();
        await _node.RequestLaneSettings(_timer, 0, new(EntryThreshold: 1200, ExitThreshold: 1100));
        await _node.ConfirmLaneSettings(_timer, 0, new(EntryThreshold: 900, ExitThreshold: 1100));

        PublishedEvents published = await React(Assert.Single(_events.Events<NaeTimeNodeLaneSettingsMismatch>()));

        NaeTimeNodeLaneSettingsChangeRequested change = Assert.IsType<NaeTimeNodeLaneSettingsChangeRequested>(Assert.Single(published.Events));
        Assert.Equal((ushort)1200, change.EntryThreshold);
        Assert.Null(change.ExitThreshold);
    }
}
