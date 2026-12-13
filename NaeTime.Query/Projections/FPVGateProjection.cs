using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;

namespace NaeTime.Query.Projections;

public class FPVGateProjection : IFPVGateProjection
{
    private readonly ConcurrentDictionary<Guid, NetworkFPVGate> _gates = new();

    public NetworkFPVGate? GetNetworkFPVGate(Guid id) => _gates.TryGetValue(id, out NetworkFPVGate? gate) ? gate : null;

    public IEnumerable<NetworkFPVGate> GetAllFPVGates() => _gates.Values;

    public FPVGateLane? GetFPVGateLane(Guid timerId, byte laneId)
        => _gates.TryGetValue(timerId, out NetworkFPVGate? gate) && laneId < gate.Lanes.Length ? gate.Lanes[laneId] : null;

    // Lane events can name a lane past the gate's current lane count (it reported fewer nodes); those are ignored
    private bool TryGetLane(Guid timerId, byte laneId, out NetworkFPVGate gate, out FPVGateLane lane)
    {
        if (_gates.TryGetValue(timerId, out NetworkFPVGate? found) && laneId < found.Lanes.Length)
        {
            gate = found;
            lane = found.Lanes[laneId];
            return true;
        }
        gate = null!;
        lane = null!;
        return false;
    }

    private static FPVGateLane NewLane(byte laneId) => new(laneId,
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false),
        new(null, null, false));

    private static FPVGateLane[] NewLanes(byte count)
    {
        FPVGateLane[] lanes = new FPVGateLane[count];
        for (byte i = 0; i < count; i++)
        {
            lanes[i] = NewLane(i);
        }
        return lanes;
    }

    private void Update(Guid timerId, Func<NetworkFPVGate, NetworkFPVGate> update)
    {
        if (_gates.TryGetValue(timerId, out NetworkFPVGate? gate))
        {
            _gates[timerId] = update(gate);
        }
    }

    private void When(FPVGateNetworkDeviceRegistered e)
        => _gates[e.TimerId] = new NetworkFPVGate(e.TimerId, e.Name, false, NewLanes(e.Lanes), e.Host, e.Port);

    private void When(FPVGateNetworkConfigurationChanged e) => Update(e.TimerId, x => x with { Host = e.Host, Port = e.Port });

    private void When(FPVGateRenamed e) => Update(e.TimerId, x => x with { Name = e.Name });

    private void When(FPVGateTimerConnected e) => Update(e.TimerId, x => x with { IsConnected = true });

    private void When(FPVGateTimerDisconnected e) => Update(e.TimerId, x => x with { IsConnected = false });

    private void When(FPVGateLaneCountChanged e) => Update(e.TimerId, gate =>
    {
        // Keep the state of the lanes that are still there
        FPVGateLane[] lanes = new FPVGateLane[e.Lanes];
        for (byte i = 0; i < e.Lanes; i++)
        {
            lanes[i] = i < gate.Lanes.Length ? gate.Lanes[i] : NewLane(i);
        }
        return gate with { Lanes = lanes };
    });

    // A value asked for afresh isn't known to be mismatched yet
    private static RequestableValue<T> Request<T>(RequestableValue<T> value, T? requested)
        => value with { Requested = requested, ConfirmedMismatch = value.ConfirmedMismatch && EqualityComparer<T?>.Default.Equals(value.Requested, requested) };

    // A value confirmed as it was asked for isn't mismatched any more
    private static RequestableValue<T> Confirm<T>(RequestableValue<T> value, T? confirmed)
        => value with { Confirmed = confirmed, ConfirmedMismatch = value.ConfirmedMismatch && !EqualityComparer<T?>.Default.Equals(value.Requested, confirmed) };

    private static RequestableValue<T> Mismatch<T>(RequestableValue<T> value, T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? value with { ConfirmedMismatch = true } : value;

    private void When(FPVGateLaneSettingsRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out NetworkFPVGate gate, out FPVGateLane lane)) return;
        FPVGateLaneSettings s = e.Settings;
        gate.Lanes[e.Lane] = lane with
        {
            IsEnabled = Request(lane.IsEnabled, s.IsEnabled),
            BandId = Request(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Request(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            EntryThreshold = Request(lane.EntryThreshold, s.EntryThreshold),
            ExitThreshold = Request(lane.ExitThreshold, s.ExitThreshold),
        };
    }

    private void When(FPVGateLaneSettingsConfirmed e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out NetworkFPVGate gate, out FPVGateLane lane)) return;
        FPVGateLaneSettings s = e.Settings;
        gate.Lanes[e.Lane] = lane with
        {
            IsEnabled = Confirm(lane.IsEnabled, s.IsEnabled),
            BandId = Confirm(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Confirm(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            EntryThreshold = Confirm(lane.EntryThreshold, s.EntryThreshold),
            ExitThreshold = Confirm(lane.ExitThreshold, s.ExitThreshold),
        };
    }

    private void When(FPVGateLaneSettingsMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out NetworkFPVGate gate, out FPVGateLane lane)) return;
        FPVGateLaneSettings desired = e.Desired;
        FPVGateLaneSettings actual = e.Actual;
        // A lane's frequency is mismatched by its frequency, whichever band it's said to be from
        bool frequencyMismatch = desired.Frequency is not null && desired.Frequency.FrequencyInMHz != actual.Frequency?.FrequencyInMHz;
        gate.Lanes[e.Lane] = lane with
        {
            IsEnabled = Mismatch(lane.IsEnabled, desired.IsEnabled, actual.IsEnabled),
            BandId = frequencyMismatch ? lane.BandId with { ConfirmedMismatch = true } : lane.BandId,
            FrequencyInMHz = frequencyMismatch ? lane.FrequencyInMHz with { ConfirmedMismatch = true } : lane.FrequencyInMHz,
            EntryThreshold = Mismatch(lane.EntryThreshold, desired.EntryThreshold, actual.EntryThreshold),
            ExitThreshold = Mismatch(lane.ExitThreshold, desired.ExitThreshold, actual.ExitThreshold),
        };
    }
}
