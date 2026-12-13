using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using Domain = NaeTime.Events.Domain;

namespace NaeTime.Command;

public class TuningCommandHandler(IAggregateRepository repository) : ITuningCommandHandler
{
    private const string _activeProfileStreamName = "activetuningprofile";

    private readonly IAggregateRepository _repository = repository;

    private static Domain.NaeTimeNodeTuning ToDomain(NodeTuning tuning)
        => new(tuning.AdcAttenuation);

    private static Domain.NaeTimeNodeLaneTuning ToDomain(NodeLaneTuning tuning)
        => new(tuning.IsAutomatic, tuning.EntryPercent, tuning.ExitPercent, tuning.AcceptPercent, tuning.TimingPercent, tuning.MinimumPeakHeight,
            tuning.PoweredMargin, tuning.FlyingMovement, tuning.MergeMilliseconds, tuning.EntryThreshold, tuning.ExitThreshold);

    private static Domain.ImmersionRCLapRFLaneTuning ToDomain(LapRFLaneTuning tuning)
        => new(tuning.Gain, tuning.Threshold);

    private static Domain.FPVGateLaneTuning ToDomain(GateLaneTuning tuning)
        => new(tuning.EntryThreshold, tuning.ExitThreshold);

    private static void ThrowIfInvalid(string? error, string parameterName)
    {
        if (error != null)
        {
            throw new ArgumentException(error, parameterName);
        }
    }

    private async Task<TuningProfile> GetProfile(Guid id)
    {
        TuningProfile? profile = await _repository.Get<TuningProfile, Guid>(id).ConfigureAwait(false);
        if (profile == null || profile.IsDeleted)
        {
            throw new ArgumentException("Tuning profile not found", nameof(id));
        }
        return profile;
    }

    private Task UpdateProfile(Guid id, Action<TuningProfile> update) => ConcurrencyException.Retry(async () =>
    {
        TuningProfile profile = await GetProfile(id).ConfigureAwait(false);
        update(profile);
        await _repository.Save(profile).ConfigureAwait(false);
    });

    private async Task<ActiveTuningProfile> GetActiveProfile()
        => await _repository.Get<ActiveTuningProfile>(_activeProfileStreamName).ConfigureAwait(false)
            ?? _repository.CreateNew<ActiveTuningProfile>();

    public Task CreateProfile(Guid id, string name) => ConcurrencyException.Retry(async () =>
    {
        TuningProfile profile = _repository.CreateNew(() => new TuningProfile(id, name));
        await _repository.Save(profile).ConfigureAwait(false);
    });

    public Task CopyProfile(Guid sourceId, Guid id, string name) => ConcurrencyException.Retry(async () =>
    {
        TuningProfile source = await GetProfile(sourceId).ConfigureAwait(false);
        TuningProfile copy = _repository.CreateNew(() => new TuningProfile(id, name));
        source.CopyInto(copy);
        await _repository.Save(copy).ConfigureAwait(false);
    });

    public Task RenameProfile(Guid id, string name) => UpdateProfile(id, x => x.Rename(name));

    public Task DeleteProfile(Guid id) => ConcurrencyException.Retry(async () =>
    {
        ActiveTuningProfile active = await GetActiveProfile().ConfigureAwait(false);
        if (active.ProfileId == id)
        {
            throw new InvalidOperationException("The active tuning profile can't be deleted");
        }

        TuningProfile profile = await GetProfile(id).ConfigureAwait(false);
        profile.Delete();
        await _repository.Save(profile).ConfigureAwait(false);
    });

    public Task ActivateProfile(Guid id) => ConcurrencyException.Retry(async () =>
    {
        await GetProfile(id).ConfigureAwait(false);

        ActiveTuningProfile active = await GetActiveProfile().ConfigureAwait(false);
        active.Activate(id);
        await _repository.Save(active, _activeProfileStreamName).ConfigureAwait(false);
    });

    public Task DeactivateProfile() => ConcurrencyException.Retry(async () =>
    {
        ActiveTuningProfile active = await GetActiveProfile().ConfigureAwait(false);
        active.Deactivate();
        await _repository.Save(active, _activeProfileStreamName).ConfigureAwait(false);
    });

    public Task SetNaeTimeNodeDefaults(Guid profileId, NodeTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetNaeTimeNodeDefaults(ToDomain(tuning)));
    }

    public Task SetNaeTimeNodeLaneDefaults(Guid profileId, NodeLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetNaeTimeNodeLaneDefaults(ToDomain(tuning)));
    }

    public Task SetImmersionRCLapRFLaneDefaults(Guid profileId, LapRFLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetImmersionRCLapRFLaneDefaults(ToDomain(tuning)));
    }

    public Task SetNaeTimeNodeOverride(Guid profileId, Guid timerId, NodeTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetNaeTimeNodeOverride(timerId, ToDomain(tuning)));
    }

    public Task ClearNaeTimeNodeOverride(Guid profileId, Guid timerId)
        => UpdateProfile(profileId, x => x.ClearNaeTimeNodeOverride(timerId));

    public Task SetNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane, NodeLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetNaeTimeNodeLaneOverride(timerId, lane, ToDomain(tuning)));
    }

    public Task ClearNaeTimeNodeLaneOverride(Guid profileId, Guid timerId, byte lane)
        => UpdateProfile(profileId, x => x.ClearNaeTimeNodeLaneOverride(timerId, lane));

    public Task SetImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane, LapRFLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetImmersionRCLapRFLaneOverride(timerId, lane, ToDomain(tuning)));
    }

    public Task ClearImmersionRCLapRFLaneOverride(Guid profileId, Guid timerId, byte lane)
        => UpdateProfile(profileId, x => x.ClearImmersionRCLapRFLaneOverride(timerId, lane));

    public Task SetNaeTimeNodePilotOverride(Guid profileId, Guid pilotId, NodeLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetNaeTimeNodePilotOverride(pilotId, ToDomain(tuning)));
    }

    public Task ClearNaeTimeNodePilotOverride(Guid profileId, Guid pilotId)
        => UpdateProfile(profileId, x => x.ClearNaeTimeNodePilotOverride(pilotId));

    public Task SetImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId, LapRFLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetImmersionRCLapRFPilotOverride(pilotId, ToDomain(tuning)));
    }

    public Task ClearImmersionRCLapRFPilotOverride(Guid profileId, Guid pilotId)
        => UpdateProfile(profileId, x => x.ClearImmersionRCLapRFPilotOverride(pilotId));

    public Task SetFPVGateLaneDefaults(Guid profileId, GateLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetFPVGateLaneDefaults(ToDomain(tuning)));
    }

    public Task SetFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane, GateLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetFPVGateLaneOverride(timerId, lane, ToDomain(tuning)));
    }

    public Task ClearFPVGateLaneOverride(Guid profileId, Guid timerId, byte lane)
        => UpdateProfile(profileId, x => x.ClearFPVGateLaneOverride(timerId, lane));

    public Task SetFPVGatePilotOverride(Guid profileId, Guid pilotId, GateLaneTuning tuning)
    {
        ThrowIfInvalid(tuning.GetValidationError(), nameof(tuning));
        return UpdateProfile(profileId, x => x.SetFPVGatePilotOverride(pilotId, ToDomain(tuning)));
    }

    public Task ClearFPVGatePilotOverride(Guid profileId, Guid pilotId)
        => UpdateProfile(profileId, x => x.ClearFPVGatePilotOverride(pilotId));
}
