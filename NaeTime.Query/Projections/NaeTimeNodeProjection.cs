using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;
using System.Net;

namespace NaeTime.Query.Projections;
public class NaeTimeNodeProjection : INaeTimeNodeProjection
{
    private readonly ConcurrentDictionary<Guid, NaeTimeNode> _nodes = new();

    public IEnumerable<NaeTimeNode> GetAllNaeTimeNodes()
        => _nodes.Values;

    public NaeTimeNodeLane? GetNaeTimeNodeLane(Guid timerId, byte laneId)
    {
        if (!_nodes.TryGetValue(timerId, out var node)) return null;
        if (laneId >= node.Lanes.Length) return null;
        return node.Lanes[laneId];
    }

    public NetworkNaeTimeNode? GetNetworkNaeTimeNode(Guid id)
    {
        if (!_nodes.TryGetValue(id, out var node)) return null;
        return node as NetworkNaeTimeNode;
    }

    // Lane events can name a lane past the node's current lane count (its
    // modules were reconfigured with fewer lanes); those are ignored
    private bool TryGetLane(Guid timerId, byte laneId, out NaeTimeNode node, out NaeTimeNodeLane lane)
    {
        if (_nodes.TryGetValue(timerId, out NaeTimeNode? found) && laneId < found.Lanes.Length)
        {
            node = found;
            lane = found.Lanes[laneId];
            return true;
        }
        node = null!;
        lane = null!;
        return false;
    }

    private static NaeTimeNodeLane NewLane(byte laneId) => new(laneId,
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false)
    );

    private static NaeTimeNodeDetectionSettings? ToQuery(NaeTimeNodeLaneDetectionSettings? s)
        => s is null ? null : new(s.IsAutomatic, s.EntryPercent, s.ExitPercent, s.AcceptPercent, s.TimingPercent, s.MinimumPeakHeight, s.PoweredMargin, s.FlyingMovement, s.MergeMilliseconds);

    private static NaeTimeNodeLane[] NewLanes(byte count)
    {
        NaeTimeNodeLane[] lanes = new NaeTimeNodeLane[count];
        for (byte i = 0; i < count; i++)
        {
            lanes[i] = NewLane(i);
        }
        return lanes;
    }

    private void When(NaeTimeNodeSerialEsp32NodeRegistered e)
    {
        var node = new NaeTimeNode(e.TimerId, e.Name, NewLanes(e.Lanes));
        _nodes[e.TimerId] = node;
    }

    private void When(NaeTimeNodeNetworkDeviceRegistered e)
    {
        var node = new NetworkNaeTimeNode(e.TimerId, e.Name, false, NewLanes(e.Lanes), e.Host, e.Port);
        _nodes[e.TimerId] = node;
    }

    private void When(NaeTimeNodeLaneCountChanged e)
    {
        if (!_nodes.TryGetValue(e.TimerId, out var node))
        {
            return;
        }

        // Keep the state of the lanes that are still there
        NaeTimeNodeLane[] lanes = new NaeTimeNodeLane[e.Lanes];
        for (byte i = 0; i < e.Lanes; i++)
        {
            lanes[i] = i < node.Lanes.Length ? node.Lanes[i] : NewLane(i);
        }
        _nodes[e.TimerId] = node with { Lanes = lanes };
    }

    private void When(NaeTimeNodeNetworkConfigurationChanged e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node) && node is NetworkNaeTimeNode net)
        {
            _nodes[e.TimerId] = net with { Host = e.Host, Port = e.Port };
        }
    }

    private void When(NaeTimeNodeRenamed e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node))
        {
            _nodes[e.TimerId] = node with { Name = e.Name };
        }
    }

    // A value asked for afresh isn't known to be mismatched yet
    private static RequestableValue<T> Request<T>(RequestableValue<T> value, T? requested)
        => value with { Requested = requested, ConfirmedMismatch = value.ConfirmedMismatch && EqualityComparer<T?>.Default.Equals(value.Requested, requested) };

    // A value confirmed as it was asked for isn't mismatched any more
    private static RequestableValue<T> Confirm<T>(RequestableValue<T> value, T? confirmed)
        => value with { Confirmed = confirmed, ConfirmedMismatch = value.ConfirmedMismatch && !EqualityComparer<T?>.Default.Equals(value.Requested, confirmed) };

    private static RequestableValue<T> Mismatch<T>(RequestableValue<T> value, T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? value with { ConfirmedMismatch = true } : value;

    private void When(NaeTimeNodeLaneSettingsRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        NaeTimeNodeLaneSettings s = e.Settings;
        node.Lanes[e.Lane] = lane with
        {
            IsEnabled = Request(lane.IsEnabled, s.IsEnabled),
            BandId = Request(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Request(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            EntryThreshold = Request(lane.EntryThreshold, s.EntryThreshold),
            ExitThreshold = Request(lane.ExitThreshold, s.ExitThreshold),
            PassColour = Request(lane.PassColour, s.PassColour),
            Detection = Request(lane.Detection, ToQuery(s.Detection)),
        };
    }

    private void When(NaeTimeNodeLaneSettingsConfirmed e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        NaeTimeNodeLaneSettings s = e.Settings;
        node.Lanes[e.Lane] = lane with
        {
            IsEnabled = Confirm(lane.IsEnabled, s.IsEnabled),
            BandId = Confirm(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Confirm(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            EntryThreshold = Confirm(lane.EntryThreshold, s.EntryThreshold),
            ExitThreshold = Confirm(lane.ExitThreshold, s.ExitThreshold),
            PassColour = Confirm(lane.PassColour, s.PassColour),
            Detection = Confirm(lane.Detection, ToQuery(s.Detection)),
        };
    }

    private void When(NaeTimeNodeLaneSettingsMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        NaeTimeNodeLaneSettings desired = e.Desired;
        NaeTimeNodeLaneSettings actual = e.Actual;
        // A lane's frequency is mismatched by its frequency, whichever band it's said to be from
        bool frequencyMismatch = desired.Frequency is not null && desired.Frequency.FrequencyInMHz != actual.Frequency?.FrequencyInMHz;
        node.Lanes[e.Lane] = lane with
        {
            IsEnabled = Mismatch(lane.IsEnabled, desired.IsEnabled, actual.IsEnabled),
            BandId = frequencyMismatch ? lane.BandId with { ConfirmedMismatch = true } : lane.BandId,
            FrequencyInMHz = frequencyMismatch ? lane.FrequencyInMHz with { ConfirmedMismatch = true } : lane.FrequencyInMHz,
            EntryThreshold = Mismatch(lane.EntryThreshold, desired.EntryThreshold, actual.EntryThreshold),
            ExitThreshold = Mismatch(lane.ExitThreshold, desired.ExitThreshold, actual.ExitThreshold),
            PassColour = Mismatch(lane.PassColour, desired.PassColour, actual.PassColour),
            Detection = Mismatch(lane.Detection, ToQuery(desired.Detection), ToQuery(actual.Detection)),
        };
    }

    private void When(NaeTimeNodeAdcAttenuationRequested e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node))
        {
            _nodes[e.TimerId] = node with { AdcAttenuation = node.AdcAttenuation with { Requested = e.Attenuation, ConfirmedMismatch = false } };
        }
    }

    private void When(NaeTimeNodeAdcAttenuationConfigured e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node))
        {
            _nodes[e.TimerId] = node with { AdcAttenuation = node.AdcAttenuation with { Confirmed = e.Attenuation } };
        }
    }

    private void When(NaeTimeNodeAdcAttenuationMismatch e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node))
        {
            _nodes[e.TimerId] = node with { AdcAttenuation = node.AdcAttenuation with { ConfirmedMismatch = true } };
        }
    }

    private void When(NaeTimeNodeTimerConnected e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node) && node is NetworkNaeTimeNode net)
        {
            _nodes[e.TimerId] = net with { IsConnected = true };
        }
    }

    private void When(NaeTimeNodeTimerDisconnected e)
    {
        if (_nodes.TryGetValue(e.TimerId, out var node) && node is NetworkNaeTimeNode net)
        {
            _nodes[e.TimerId] = net with { IsConnected = false };
        }
    }
}
