using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;
using System.Net;

namespace NaeTime.Query.Projections;
public class ImmersionRCProjection : IImmersionRCProjection
{
    private readonly ConcurrentDictionary<Guid, ImmersionRCLapRF> _timers = new();

    public Ethernet8ChannelImmersionRCLapRF? GetImmersionRCLapRF(Guid id)
    {
        if (!_timers.TryGetValue(id, out ImmersionRCLapRF? timer))
        {
            return null;
        }

        return timer as Ethernet8ChannelImmersionRCLapRF;
    }

    public IEnumerable<ImmersionRCLapRF> GetAllImmersionRCLapRFs()
    {
        return _timers.Values;
    }
    public ImmersionRCLapRFLane? GetImmersionRCLapRFLane(Guid timerId, byte laneId)
    {
        if (_timers.TryGetValue(timerId, out ImmersionRCLapRF? timer))
        {
            return timer.Lanes[laneId];
        }
        return null;
    }
    private void When(ImmersionRCLapRFNetworkDeviceRegistered register)
    {
        ImmersionRCLapRFLane[] lanes = new ImmersionRCLapRFLane[register.Lanes];
        for (byte i = 0; i < register.Lanes; i++)
        {
            lanes[i] = new ImmersionRCLapRFLane(i, new(false, false, false), new(null, null, false), new(null, null, false), new(null, null, false), new(0, 0, false));
        }

        Ethernet8ChannelImmersionRCLapRF timer = new(register.TimerId, register.Name, false, lanes, register.IPAddress, register.Port);
        _timers[register.TimerId] = timer;
    }
    private void When(ImmersionRCLapRFNetworkConfigurationChanged configured)
    {
        if (_timers.TryGetValue(configured.TimerId, out var timer) && timer is Ethernet8ChannelImmersionRCLapRF ethTimer)
        {
            _timers[configured.TimerId] = ethTimer with { IPAddress = configured.IPAddress, Port = configured.Port };
        }
    }
    private void When(ImmersionRCLapRFRenamed rename)
    {
        if (_timers.TryGetValue(rename.TimerId, out var timer))
        {
            _timers[rename.TimerId] = timer with { Name = rename.Name };
        }
    }

    // The lanes are created before the LapRF is registered, so there may not be anywhere to put their settings yet
    private bool TryGetLane(Guid timerId, byte laneId, out ImmersionRCLapRF timer, out ImmersionRCLapRFLane lane)
    {
        if (_timers.TryGetValue(timerId, out ImmersionRCLapRF? found) && laneId < found.Lanes.Length)
        {
            timer = found;
            lane = found.Lanes[laneId];
            return true;
        }
        timer = null!;
        lane = null!;
        return false;
    }

    // A value asked for afresh isn't known to be mismatched yet
    private static RequestableValue<T> Request<T>(RequestableValue<T> value, T? requested)
        => value with { Requested = requested, ConfirmedMismatch = value.ConfirmedMismatch && EqualityComparer<T?>.Default.Equals(value.Requested, requested) };

    // A value confirmed as it was asked for isn't mismatched any more
    private static RequestableValue<T> Confirm<T>(RequestableValue<T> value, T? confirmed)
        => value with { Confirmed = confirmed, ConfirmedMismatch = value.ConfirmedMismatch && !EqualityComparer<T?>.Default.Equals(value.Requested, confirmed) };

    private static RequestableValue<T> Mismatch<T>(RequestableValue<T> value, T? desired, T? actual)
        => desired is not null && !EqualityComparer<T?>.Default.Equals(desired, actual) ? value with { ConfirmedMismatch = true } : value;

    private void When(ImmersionRCLapRFLaneSettingsRequested e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var timer, out var lane)) return;
        ImmersionRCLapRFLaneSettings s = e.Settings;
        timer.Lanes[e.Lane] = lane with
        {
            IsEnabled = Request(lane.IsEnabled, s.IsEnabled ?? false),
            BandId = Request(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Request(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            Gain = Request(lane.Gain, s.Gain),
            Threshold = Request(lane.Threshold, s.Threshold),
        };
    }

    private void When(ImmersionRCLapRFLaneSettingsConfirmed e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var timer, out var lane)) return;
        ImmersionRCLapRFLaneSettings s = e.Settings;
        timer.Lanes[e.Lane] = lane with
        {
            IsEnabled = Confirm(lane.IsEnabled, s.IsEnabled ?? false),
            BandId = Confirm(lane.BandId, s.Frequency?.BandId),
            FrequencyInMHz = Confirm(lane.FrequencyInMHz, s.Frequency?.FrequencyInMHz),
            Gain = Confirm(lane.Gain, s.Gain),
            Threshold = Confirm(lane.Threshold, s.Threshold),
        };
    }

    private void When(ImmersionRCLapRFLaneSettingsMismatch e)
    {
        if (!TryGetLane(e.TimerId, e.Lane, out var timer, out var lane)) return;
        ImmersionRCLapRFLaneSettings desired = e.Desired;
        ImmersionRCLapRFLaneSettings actual = e.Actual;
        // A lane's frequency is mismatched by its frequency, whichever band it's said to be from
        bool frequencyMismatch = desired.Frequency is not null && desired.Frequency.FrequencyInMHz != actual.Frequency?.FrequencyInMHz;
        timer.Lanes[e.Lane] = lane with
        {
            IsEnabled = desired.IsEnabled is bool enabled && enabled != actual.IsEnabled ? lane.IsEnabled with { ConfirmedMismatch = true } : lane.IsEnabled,
            BandId = frequencyMismatch ? lane.BandId with { ConfirmedMismatch = true } : lane.BandId,
            FrequencyInMHz = frequencyMismatch ? lane.FrequencyInMHz with { ConfirmedMismatch = true } : lane.FrequencyInMHz,
            Gain = Mismatch(lane.Gain, desired.Gain, actual.Gain),
            Threshold = Mismatch(lane.Threshold, desired.Threshold, actual.Threshold),
        };
    }

    private void When(ImmersionRCLapRFTimerConnected connected)
    {
        if (_timers.TryGetValue(connected.TimerId, out var timer))
        {
            _timers[connected.TimerId] = timer with { IsConnected = true };
        }
    }
    private void When(ImmersionRCLapRFTimerDisconnected disconnected)
    {
        if (_timers.TryGetValue(disconnected.TimerId, out var timer))
        {
            _timers[disconnected.TimerId] = timer with { IsConnected = false };
        }
    }
}
