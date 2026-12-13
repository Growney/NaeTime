using NaeTime.Events.Domain;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;
using System.Collections.Concurrent;

namespace NaeTime.Query.Projections;

public class TuningProfileProjection : ITuningProfileProjection
{
    private readonly ConcurrentDictionary<Guid, TuningProfile> _profiles = new();
    private Guid? _activeProfileId;

    private static NaeTimeNodeTuningSettings FromDomain(NaeTimeNodeTuning tuning) => new(tuning.AdcAttenuation);

    private static NaeTimeNodeLaneTuningSettings FromDomain(NaeTimeNodeLaneTuning tuning)
        => new(tuning.IsAutomatic, tuning.EntryPercent, tuning.ExitPercent, tuning.AcceptPercent, tuning.TimingPercent, tuning.MinimumPeakHeight,
            tuning.PoweredMargin, tuning.FlyingMovement, tuning.MergeMilliseconds, tuning.EntryThreshold, tuning.ExitThreshold);

    private static ImmersionRCLapRFLaneTuningSettings FromDomain(ImmersionRCLapRFLaneTuning tuning) => new(tuning.Gain, tuning.Threshold);

    private static FPVGateLaneTuningSettings FromDomain(FPVGateLaneTuning tuning) => new(tuning.EntryThreshold, tuning.ExitThreshold);

    private void Update(Guid profileId, Func<TuningProfile, TuningProfile> update)
    {
        if (_profiles.TryGetValue(profileId, out TuningProfile? profile))
        {
            _profiles[profileId] = update(profile);
        }
    }

    /// <summary>The list with the item matching <paramref name="matches"/> replaced by <paramref name="item"/>, or removed if it's null.</summary>
    private static T[] Replace<T>(IReadOnlyList<T> items, Func<T, bool> matches, T? item) where T : class
    {
        List<T> result = items.Where(x => !matches(x)).ToList();
        if (item != null)
        {
            result.Add(item);
        }
        return [.. result];
    }

    private void When(TuningProfileCreated e)
    {
        _profiles[e.ProfileId] = new TuningProfile(e.ProfileId, e.Name, false, NaeTimeNodeTuningSettings.Empty, NaeTimeNodeLaneTuningSettings.Empty, ImmersionRCLapRFLaneTuningSettings.Empty, [], [], [], [], []);
    }

    private void When(TuningProfileRenamed e) => Update(e.ProfileId, x => x with { Name = e.Name });
    private void When(TuningProfileDeleted e) => _profiles.TryRemove(e.ProfileId, out _);

    private void When(TuningProfileNaeTimeNodeDefaultsSet e) => Update(e.ProfileId, x => x with { NaeTimeNodeDefaults = FromDomain(e.Tuning) });
    private void When(TuningProfileNaeTimeNodeLaneDefaultsSet e) => Update(e.ProfileId, x => x with { NaeTimeNodeLaneDefaults = FromDomain(e.Tuning) });
    private void When(TuningProfileImmersionRCLapRFLaneDefaultsSet e) => Update(e.ProfileId, x => x with { ImmersionRCLapRFLaneDefaults = FromDomain(e.Tuning) });

    private void When(TuningProfileNaeTimeNodeOverrideSet e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodeOverrides = Replace(x.NaeTimeNodeOverrides, o => o.TimerId == e.TimerId, new NaeTimeNodeTuningOverride(e.TimerId, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileNaeTimeNodeOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodeOverrides = Replace<NaeTimeNodeTuningOverride>(x.NaeTimeNodeOverrides, o => o.TimerId == e.TimerId, null),
    });

    private void When(TuningProfileNaeTimeNodeLaneOverrideSet e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodeLaneOverrides = Replace(x.NaeTimeNodeLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, new NaeTimeNodeLaneTuningOverride(e.TimerId, e.Lane, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileNaeTimeNodeLaneOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodeLaneOverrides = Replace<NaeTimeNodeLaneTuningOverride>(x.NaeTimeNodeLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, null),
    });

    private void When(TuningProfileImmersionRCLapRFLaneOverrideSet e) => Update(e.ProfileId, x => x with
    {
        ImmersionRCLapRFLaneOverrides = Replace(x.ImmersionRCLapRFLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, new ImmersionRCLapRFLaneTuningOverride(e.TimerId, e.Lane, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileImmersionRCLapRFLaneOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        ImmersionRCLapRFLaneOverrides = Replace<ImmersionRCLapRFLaneTuningOverride>(x.ImmersionRCLapRFLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, null),
    });

    private void When(TuningProfileNaeTimeNodePilotOverrideSet e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodePilotOverrides = Replace(x.NaeTimeNodePilotOverrides, o => o.PilotId == e.PilotId, new NaeTimeNodePilotTuningOverride(e.PilotId, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileNaeTimeNodePilotOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        NaeTimeNodePilotOverrides = Replace<NaeTimeNodePilotTuningOverride>(x.NaeTimeNodePilotOverrides, o => o.PilotId == e.PilotId, null),
    });

    private void When(TuningProfileImmersionRCLapRFPilotOverrideSet e) => Update(e.ProfileId, x => x with
    {
        ImmersionRCLapRFPilotOverrides = Replace(x.ImmersionRCLapRFPilotOverrides, o => o.PilotId == e.PilotId, new ImmersionRCLapRFPilotTuningOverride(e.PilotId, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileImmersionRCLapRFPilotOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        ImmersionRCLapRFPilotOverrides = Replace<ImmersionRCLapRFPilotTuningOverride>(x.ImmersionRCLapRFPilotOverrides, o => o.PilotId == e.PilotId, null),
    });

    private void When(TuningProfileFPVGateLaneDefaultsSet e) => Update(e.ProfileId, x => x with { FPVGateLaneDefaults = FromDomain(e.Tuning) });

    private void When(TuningProfileFPVGateLaneOverrideSet e) => Update(e.ProfileId, x => x with
    {
        FPVGateLaneOverrides = Replace(x.FPVGateLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, new FPVGateLaneTuningOverride(e.TimerId, e.Lane, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileFPVGateLaneOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        FPVGateLaneOverrides = Replace<FPVGateLaneTuningOverride>(x.FPVGateLaneOverrides, o => o.TimerId == e.TimerId && o.Lane == e.Lane, null),
    });

    private void When(TuningProfileFPVGatePilotOverrideSet e) => Update(e.ProfileId, x => x with
    {
        FPVGatePilotOverrides = Replace(x.FPVGatePilotOverrides, o => o.PilotId == e.PilotId, new FPVGatePilotTuningOverride(e.PilotId, FromDomain(e.Tuning))),
    });
    private void When(TuningProfileFPVGatePilotOverrideCleared e) => Update(e.ProfileId, x => x with
    {
        FPVGatePilotOverrides = Replace<FPVGatePilotTuningOverride>(x.FPVGatePilotOverrides, o => o.PilotId == e.PilotId, null),
    });

    private void When(TuningProfileActivated e) => _activeProfileId = e.ProfileId;
    private void When(TuningProfileDeactivated e)
    {
        if (_activeProfileId == e.ProfileId)
        {
            _activeProfileId = null;
        }
    }

    private TuningProfile WithActive(TuningProfile profile) => profile with { IsActive = profile.Id == _activeProfileId };

    public IEnumerable<TuningProfileSummary> GetProfiles()
        => _profiles.Values.Select(x => new TuningProfileSummary(x.Id, x.Name, x.Id == _activeProfileId)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public TuningProfile? GetProfile(Guid id)
        => _profiles.TryGetValue(id, out TuningProfile? profile) ? WithActive(profile) : null;

    public TuningProfile? GetActiveProfile()
        => _activeProfileId.HasValue ? GetProfile(_activeProfileId.Value) : null;
}
