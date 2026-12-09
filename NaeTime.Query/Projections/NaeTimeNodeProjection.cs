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
        new(null, null, false)
    );

    private static NaeTimeNodeDetectionSettings ToQuery(NaeTimeNodeLaneDetectionSettings s)
        => new(s.IsAutomatic, s.EntryPercent, s.ExitPercent, s.AcceptPercent, s.TimingPercent, s.MinimumPeakHeight, s.PoweredMargin, s.FlyingMovement, s.MergeMilliseconds);

    private void When(NaeTimeNodeLaneDetectionRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { Detection = lane.Detection with { Requested = ToQuery(e.Settings), ConfirmedMismatch = false } };
    }

    private void When(NaeTimeNodeLaneDetectionConfigured e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { Detection = lane.Detection with { Confirmed = ToQuery(e.Settings) } };
    }

    private void When(NaeTimeNodeLaneDetectionMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { Detection = lane.Detection with { ConfirmedMismatch = true } };
    }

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

    private void When(NaeTimeNodeLaneEnableRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { IsEnabled = lane.IsEnabled with { Requested = true } };
    }

    private void When(NaeTimeNodeLaneDisableRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { IsEnabled = lane.IsEnabled with { Requested = false } };
    }

    private void When(NaeTimeNodeLaneEnabled e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { IsEnabled = lane.IsEnabled with { Confirmed = true } };
    }

    private void When(NaeTimeNodeLaneDisabled e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { IsEnabled = lane.IsEnabled with { Confirmed = false } };
    }

    private void When(NaeTimeNodeLaneStatusMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { IsEnabled = lane.IsEnabled with { ConfirmedMismatch = true } };
    }

    private void When(NaeTimeNodeLaneFrequencyRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with
        {
            BandId = lane.BandId with { Requested = e.BandId },
            FrequencyInMHz = lane.FrequencyInMHz with { Requested = e.FrequencyInMHz }
        };
    }

    private void When(NaeTimeNodeLaneFrequencyTuned e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with
        {
            BandId = lane.BandId with { Confirmed = e.BandId },
            FrequencyInMHz = lane.FrequencyInMHz with { Confirmed = e.FrequencyInMHz }
        };
    }

    private void When(NaeTimeNodeLaneFrequencyMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with
        {
            BandId = lane.BandId with { ConfirmedMismatch = true },
            FrequencyInMHz = lane.FrequencyInMHz with { ConfirmedMismatch = true }
        };
    }

    private void When(NaeTimeNodeLaneEntryThresholdRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { EntryThreshold = lane.EntryThreshold with { Requested = e.Threshold } };
    }

    private void When(NaeTimeNodeLaneEntryThresholdConfigured e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { EntryThreshold = lane.EntryThreshold with { Confirmed = e.Threshold } };
    }

    private void When(NaeTimeNodeLaneEntryThresholdMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { EntryThreshold = lane.EntryThreshold with { ConfirmedMismatch = true } };
    }

    private void When(NaeTimeNodeLaneExitThresholdRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { ExitThreshold = lane.ExitThreshold with { Requested = e.Threshold } };
    }

    private void When(NaeTimeNodeLaneExitThresholdConfigured e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { ExitThreshold = lane.ExitThreshold with { Confirmed = e.Threshold } };
    }

    private void When(NaeTimeNodeLaneExitThresholdMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var node, out var lane)) return;
        node.Lanes[e.Lane] = lane with { ExitThreshold = lane.ExitThreshold with { ConfirmedMismatch = true } };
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
