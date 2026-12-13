using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Command.Aggregates;

/// <summary>
/// The settings asked of an FPVGate lane and the settings the gate has confirmed it has. A change to any of them raises one event
/// carrying all of them, so whatever reacts never has to piece a lane's settings together from several events.
/// </summary>
public class FPVGateLane : AggregateRoot<FPVGateLane.FPVGateLaneId>
{
    private enum LaneStatus
    {
        Mismatched,
        Pending,
        Confirmed,
    }

    public record FPVGateLaneId(Guid TimerId, byte LaneId)
    {
        public override string ToString() => $"{TimerId}-{LaneId}";
    }

    private static readonly FPVGateLaneSettings _none = new(null, null, null, null);

    private FPVGateLaneSettings _requested = _none;
    private FPVGateLaneSettings _confirmed = _none;

    private LaneStatus _status = LaneStatus.Pending;

    public FPVGateLane() { }

    public FPVGateLane(Guid timerId, byte laneId)
    {
        Raise(new FPVGateLaneCreated(timerId, laneId));
    }

    private void When(FPVGateLaneCreated created) => Id = new FPVGateLaneId(created.TimerId, created.LaneId);

    private void When(FPVGateLaneSettingsRequested requested) => _requested = requested.Settings;
    private void When(FPVGateLaneSettingsConfirmed confirmed) => _confirmed = confirmed.Settings;

    private void When(TimerLaneMismatch _) => _status = LaneStatus.Mismatched;
    private void When(TimerLanePending _) => _status = LaneStatus.Pending;
    private void When(TimerLaneConfirmed _) => _status = LaneStatus.Confirmed;

    private void CheckAndRaiseMismatch()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Mismatched)
        {
            Raise(new TimerLaneMismatch(Id.TimerId, Id.LaneId));
        }
    }

    private void CheckAndRaisePending()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Pending)
        {
            Raise(new TimerLanePending(Id.TimerId, Id.LaneId));
        }
    }

    private void CheckAndRaiseConfirmed()
    {
        ThrowIfIdNotSet();
        if (_status != LaneStatus.Confirmed)
        {
            Raise(new TimerLaneConfirmed(Id.TimerId, Id.LaneId));
        }
    }

    /// <returns>Each value in <paramref name="change"/>, and the value in <paramref name="before"/> where it doesn't have one.</returns>
    private static FPVGateLaneSettings Merge(FPVGateLaneSettings before, FPVGateLaneSettings change)
        => new(change.IsEnabled ?? before.IsEnabled,
            change.Frequency ?? before.Frequency,
            change.EntryThreshold ?? before.EntryThreshold,
            change.ExitThreshold ?? before.ExitThreshold);

    /// <returns>
    /// Whether a value asked for in <paramref name="desired"/> is different in <paramref name="actual"/>. Values <paramref name="actual"/>
    /// doesn't have count as different only if <paramref name="unknownDiffers"/>. Frequencies are compared without their band.
    /// </returns>
    private static bool Differs(FPVGateLaneSettings desired, FPVGateLaneSettings actual, bool unknownDiffers)
    {
        return ValueDiffers(desired.IsEnabled, actual.IsEnabled)
            || ValueDiffers(desired.Frequency?.FrequencyInMHz, actual.Frequency?.FrequencyInMHz)
            || ValueDiffers(desired.EntryThreshold, actual.EntryThreshold)
            || ValueDiffers(desired.ExitThreshold, actual.ExitThreshold);

        bool ValueDiffers<T>(T? wanted, T? has)
            => wanted is not null && (has is null ? unknownDiffers : !EqualityComparer<T>.Default.Equals(wanted, has));
    }

    /// <param name="change">The settings to change; null values stay as they were asked for before.</param>
    public void RequestSettings(FPVGateLaneSettings change)
    {
        ThrowIfIdNotSet();

        if (change == _none)
        {
            return;
        }

        FPVGateLaneSettings requested = Merge(_requested, change);
        Raise(new FPVGateLaneSettingsRequested(Id.TimerId, Id.LaneId, requested));

        if (Differs(requested, _confirmed, unknownDiffers: true))
        {
            CheckAndRaisePending();
        }
        else
        {
            CheckAndRaiseConfirmed();
        }
    }

    /// <param name="change">The settings the gate has; null values stay as they were confirmed before.</param>
    public void ConfirmSettings(FPVGateLaneSettings change)
    {
        ThrowIfIdNotSet();

        FPVGateLaneSettings confirmed = Merge(_confirmed, change);
        if (confirmed != _confirmed)
        {
            Raise(new FPVGateLaneSettingsConfirmed(Id.TimerId, Id.LaneId, confirmed));
        }

        // Only what's just been confirmed can be a mismatch, anything else asked for may still be on its way to the gate
        if (Differs(_requested, change, unknownDiffers: false))
        {
            Raise(new FPVGateLaneSettingsMismatch(Id.TimerId, Id.LaneId, _requested, confirmed));
            CheckAndRaiseMismatch();
        }
        else if (!Differs(_requested, confirmed, unknownDiffers: true))
        {
            CheckAndRaiseConfirmed();
        }
    }

    /// <param name="settings">Only the settings that couldn't be set.</param>
    public void FailSettings(FPVGateLaneSettings settings, string reason)
    {
        ThrowIfIdNotSet();

        Raise(new FPVGateLaneSettingsConfigurationFailed(Id.TimerId, Id.LaneId, settings, reason));
        CheckAndRaiseMismatch();
    }
}
