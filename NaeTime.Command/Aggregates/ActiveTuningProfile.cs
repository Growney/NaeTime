using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Command.Aggregates;

/// <summary>Which tuning profile is applied to the timers, if any. A single stream, like <see cref="ActiveSession"/>.</summary>
public class ActiveTuningProfile : AggregateRoot
{
    private Guid? _profileId;

    public Guid? ProfileId => _profileId;

    public void Activate(Guid profileId)
    {
        if (_profileId == profileId)
        {
            return;
        }

        if (_profileId.HasValue)
        {
            Raise(new TuningProfileDeactivated(_profileId.Value));
        }
        Raise(new TuningProfileActivated(profileId));
    }

    public void Deactivate()
    {
        if (_profileId.HasValue)
        {
            Raise(new TuningProfileDeactivated(_profileId.Value));
        }
    }

    private void When(TuningProfileActivated activated) => _profileId = activated.ProfileId;
    private void When(TuningProfileDeactivated _) => _profileId = null;
}
