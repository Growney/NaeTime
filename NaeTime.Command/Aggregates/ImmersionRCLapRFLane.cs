using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Command.Aggregates;

/// <summary>
/// The settings asked of a LapRF lane and the settings the LapRF has confirmed it has. A change to any of them raises one event
/// carrying all of them, so whatever reacts never has to piece a lane's settings together from several events.
/// </summary>
public class ImmersionRCLapRFLane : AggregateRoot<ImmersionRCLapRFLane.ImmersionRCLapRFLaneId>
{
    private enum LaneStatus
    {
        Mismatched,
        Pending,
        Confirmed,
    }
    public record ImmersionRCLapRFLaneId(Guid SessionId, byte LaneId)
    {
        public override string ToString() => $"{SessionId}-{LaneId}";

    }

    private static readonly ImmersionRCLapRFLaneSettings _none = new(null, null, null, null);

    private ImmersionRCLapRFLaneSettings _requested = _none;
    private ImmersionRCLapRFLaneSettings _confirmed = _none;

    private LaneStatus _status = LaneStatus.Pending;

    public ImmersionRCLapRFLane(Guid timerId, byte laneId)
    {
        Raise(new ImmersionRCLapRFLaneCreated(timerId, laneId));
    }
    public ImmersionRCLapRFLane()
    {
    }
    private void When(ImmersionRCLapRFLaneCreated created)
    {
        Id = new ImmersionRCLapRFLaneId(created.TimerId, created.LaneId);
    }

    private void When(ImmersionRCLapRFLaneSettingsRequested requested) => _requested = requested.Settings;
    private void When(ImmersionRCLapRFLaneSettingsConfirmed confirmed) => _confirmed = confirmed.Settings;

    private void When(TimerLaneMismatch _) => _status = LaneStatus.Mismatched;
    private void When(TimerLanePending _) => _status = LaneStatus.Pending;
    private void When(TimerLaneConfirmed _) => _status = LaneStatus.Confirmed;

    private void CheckAndRaiseMismatch()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Mismatched)
        {
            Raise(new TimerLaneMismatch(Id.SessionId, Id.LaneId));
        }
    }
    private void CheckAndRaisePending()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Pending)
        {
            Raise(new TimerLanePending(Id.SessionId, Id.LaneId));
        }
    }
    private void CheckAndRaiseConfirmed()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Confirmed)
        {
            Raise(new TimerLaneConfirmed(Id.SessionId, Id.LaneId));
        }
    }

    /// <returns>Each value in <paramref name="change"/>, and the value in <paramref name="before"/> where it doesn't have one.</returns>
    private static ImmersionRCLapRFLaneSettings Merge(ImmersionRCLapRFLaneSettings before, ImmersionRCLapRFLaneSettings change)
        => new(change.IsEnabled ?? before.IsEnabled,
            change.Frequency ?? before.Frequency,
            change.Gain ?? before.Gain,
            change.Threshold ?? before.Threshold);

    /// <returns>
    /// Whether a value asked for in <paramref name="desired"/> is different in <paramref name="actual"/>. Values <paramref name="actual"/>
    /// doesn't have count as different only if <paramref name="unknownDiffers"/>. Frequencies are compared without their band.
    /// </returns>
    private static bool Differs(ImmersionRCLapRFLaneSettings desired, ImmersionRCLapRFLaneSettings actual, bool unknownDiffers)
    {
        return ValueDiffers(desired.IsEnabled, actual.IsEnabled)
            || ValueDiffers(desired.Frequency?.FrequencyInMHz, actual.Frequency?.FrequencyInMHz)
            || ValueDiffers(desired.Gain, actual.Gain)
            || ValueDiffers(desired.Threshold, actual.Threshold);

        bool ValueDiffers<T>(T? wanted, T? has)
            => wanted is not null && (has is null ? unknownDiffers : !EqualityComparer<T>.Default.Equals(wanted, has));
    }

    /// <param name="change">The settings to change; null values stay as they were asked for before.</param>
    public void RequestSettings(ImmersionRCLapRFLaneSettings change)
    {
        ThrowIfIdNotSet();

        if (change == _none)
        {
            return;
        }

        ImmersionRCLapRFLaneSettings requested = Merge(_requested, change);
        Raise(new ImmersionRCLapRFLaneSettingsRequested(Id.SessionId, Id.LaneId, requested));

        if (Differs(requested, _confirmed, unknownDiffers: true))
        {
            CheckAndRaisePending();
        }
        else
        {
            CheckAndRaiseConfirmed();
        }
    }

    /// <param name="change">The settings the LapRF has; null values stay as they were confirmed before.</param>
    public void ConfirmSettings(ImmersionRCLapRFLaneSettings change)
    {
        ThrowIfIdNotSet();

        ImmersionRCLapRFLaneSettings confirmed = Merge(_confirmed, change);
        if (confirmed != _confirmed)
        {
            Raise(new ImmersionRCLapRFLaneSettingsConfirmed(Id.SessionId, Id.LaneId, confirmed));
        }

        // Only what's just been confirmed can be a mismatch, anything else asked for may still be on its way to the LapRF
        if (Differs(_requested, change, unknownDiffers: false))
        {
            Raise(new ImmersionRCLapRFLaneSettingsMismatch(Id.SessionId, Id.LaneId, _requested, confirmed));
            CheckAndRaiseMismatch();
        }
        else if (!Differs(_requested, confirmed, unknownDiffers: true))
        {
            CheckAndRaiseConfirmed();
        }
    }

    /// <param name="settings">Only the settings that couldn't be set.</param>
    public void FailSettings(ImmersionRCLapRFLaneSettings settings, string reason)
    {
        ThrowIfIdNotSet();

        Raise(new ImmersionRCLapRFLaneSettingsConfigurationFailed(Id.SessionId, Id.LaneId, settings, reason));
        CheckAndRaiseMismatch();
    }
}
