using EventDbLite.Aggregates;
using NaeTime.Events.Domain;

namespace NaeTime.Command.Aggregates;

/// <summary>
/// A named set of timer tuning (e.g. indoors or outdoors): defaults for each type of timer, then overrides for particular timers,
/// timer lanes and pilots. Only the values an override sets replace the ones below it.
/// </summary>
public class TuningProfile : AggregateRoot<Guid>
{
    private static readonly NaeTimeNodeTuning _emptyNode = new(null);
    private static readonly NaeTimeNodeLaneTuning _emptyNodeLane = new(null, null, null, null, null, null, null, null, null, null, null);
    private static readonly ImmersionRCLapRFLaneTuning _emptyLapRFLane = new(null, null);
    private static readonly FPVGateLaneTuning _emptyFPVGateLane = new(null, null);

    private string _name = string.Empty;
    private bool _isDeleted;

    private NaeTimeNodeTuning _naeTimeNodeDefaults = _emptyNode;
    private NaeTimeNodeLaneTuning _naeTimeNodeLaneDefaults = _emptyNodeLane;
    private ImmersionRCLapRFLaneTuning _immersionRCLapRFLaneDefaults = _emptyLapRFLane;

    private readonly Dictionary<Guid, NaeTimeNodeTuning> _naeTimeNodeOverrides = [];
    private readonly Dictionary<(Guid TimerId, byte Lane), NaeTimeNodeLaneTuning> _naeTimeNodeLaneOverrides = [];
    private readonly Dictionary<(Guid TimerId, byte Lane), ImmersionRCLapRFLaneTuning> _immersionRCLapRFLaneOverrides = [];
    private readonly Dictionary<Guid, NaeTimeNodeLaneTuning> _naeTimeNodePilotOverrides = [];
    private readonly Dictionary<Guid, ImmersionRCLapRFLaneTuning> _immersionRCLapRFPilotOverrides = [];

    private FPVGateLaneTuning _fpvGateLaneDefaults = _emptyFPVGateLane;
    private readonly Dictionary<(Guid TimerId, byte Lane), FPVGateLaneTuning> _fpvGateLaneOverrides = [];
    private readonly Dictionary<Guid, FPVGateLaneTuning> _fpvGatePilotOverrides = [];

    public TuningProfile() { }

    public TuningProfile(Guid id, string name)
    {
        Raise(new TuningProfileCreated(id, ValidName(name)));
    }

    public bool IsDeleted => _isDeleted;

    private static string ValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A tuning profile needs a name", nameof(name));
        }
        return name.Trim();
    }

    private void ThrowIfNotUsable()
    {
        ThrowIfIdNotSet();
        if (_isDeleted)
        {
            throw new InvalidOperationException("The tuning profile has been deleted");
        }
    }

    private void When(TuningProfileCreated created)
    {
        Id = created.ProfileId;
        _name = created.Name;
    }
    private void When(TuningProfileRenamed renamed) => _name = renamed.Name;
    private void When(TuningProfileDeleted _) => _isDeleted = true;

    private void When(TuningProfileNaeTimeNodeDefaultsSet set) => _naeTimeNodeDefaults = set.Tuning;
    private void When(TuningProfileNaeTimeNodeLaneDefaultsSet set) => _naeTimeNodeLaneDefaults = set.Tuning;
    private void When(TuningProfileImmersionRCLapRFLaneDefaultsSet set) => _immersionRCLapRFLaneDefaults = set.Tuning;

    private void When(TuningProfileNaeTimeNodeOverrideSet set) => _naeTimeNodeOverrides[set.TimerId] = set.Tuning;
    private void When(TuningProfileNaeTimeNodeOverrideCleared cleared) => _naeTimeNodeOverrides.Remove(cleared.TimerId);
    private void When(TuningProfileNaeTimeNodeLaneOverrideSet set) => _naeTimeNodeLaneOverrides[(set.TimerId, set.Lane)] = set.Tuning;
    private void When(TuningProfileNaeTimeNodeLaneOverrideCleared cleared) => _naeTimeNodeLaneOverrides.Remove((cleared.TimerId, cleared.Lane));
    private void When(TuningProfileImmersionRCLapRFLaneOverrideSet set) => _immersionRCLapRFLaneOverrides[(set.TimerId, set.Lane)] = set.Tuning;
    private void When(TuningProfileImmersionRCLapRFLaneOverrideCleared cleared) => _immersionRCLapRFLaneOverrides.Remove((cleared.TimerId, cleared.Lane));

    private void When(TuningProfileNaeTimeNodePilotOverrideSet set) => _naeTimeNodePilotOverrides[set.PilotId] = set.Tuning;
    private void When(TuningProfileNaeTimeNodePilotOverrideCleared cleared) => _naeTimeNodePilotOverrides.Remove(cleared.PilotId);
    private void When(TuningProfileImmersionRCLapRFPilotOverrideSet set) => _immersionRCLapRFPilotOverrides[set.PilotId] = set.Tuning;
    private void When(TuningProfileImmersionRCLapRFPilotOverrideCleared cleared) => _immersionRCLapRFPilotOverrides.Remove(cleared.PilotId);

    private void When(TuningProfileFPVGateLaneDefaultsSet set) => _fpvGateLaneDefaults = set.Tuning;
    private void When(TuningProfileFPVGateLaneOverrideSet set) => _fpvGateLaneOverrides[(set.TimerId, set.Lane)] = set.Tuning;
    private void When(TuningProfileFPVGateLaneOverrideCleared cleared) => _fpvGateLaneOverrides.Remove((cleared.TimerId, cleared.Lane));
    private void When(TuningProfileFPVGatePilotOverrideSet set) => _fpvGatePilotOverrides[set.PilotId] = set.Tuning;
    private void When(TuningProfileFPVGatePilotOverrideCleared cleared) => _fpvGatePilotOverrides.Remove(cleared.PilotId);

    public void Rename(string name)
    {
        ThrowIfNotUsable();
        name = ValidName(name);
        if (name == _name)
        {
            return;
        }
        Raise(new TuningProfileRenamed(Id, name));
    }

    public void Delete()
    {
        ThrowIfIdNotSet();
        if (_isDeleted)
        {
            return;
        }
        Raise(new TuningProfileDeleted(Id));
    }

    public void SetNaeTimeNodeDefaults(NaeTimeNodeTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning != _naeTimeNodeDefaults)
        {
            Raise(new TuningProfileNaeTimeNodeDefaultsSet(Id, tuning));
        }
    }

    public void SetNaeTimeNodeLaneDefaults(NaeTimeNodeLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning != _naeTimeNodeLaneDefaults)
        {
            Raise(new TuningProfileNaeTimeNodeLaneDefaultsSet(Id, tuning));
        }
    }

    public void SetImmersionRCLapRFLaneDefaults(ImmersionRCLapRFLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning != _immersionRCLapRFLaneDefaults)
        {
            Raise(new TuningProfileImmersionRCLapRFLaneDefaultsSet(Id, tuning));
        }
    }

    public void SetNaeTimeNodeOverride(Guid timerId, NaeTimeNodeTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyNode)
        {
            ClearNaeTimeNodeOverride(timerId);
        }
        else if (!_naeTimeNodeOverrides.TryGetValue(timerId, out NaeTimeNodeTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileNaeTimeNodeOverrideSet(Id, timerId, tuning));
        }
    }

    public void ClearNaeTimeNodeOverride(Guid timerId)
    {
        ThrowIfNotUsable();
        if (_naeTimeNodeOverrides.ContainsKey(timerId))
        {
            Raise(new TuningProfileNaeTimeNodeOverrideCleared(Id, timerId));
        }
    }

    public void SetNaeTimeNodeLaneOverride(Guid timerId, byte lane, NaeTimeNodeLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyNodeLane)
        {
            ClearNaeTimeNodeLaneOverride(timerId, lane);
        }
        else if (!_naeTimeNodeLaneOverrides.TryGetValue((timerId, lane), out NaeTimeNodeLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileNaeTimeNodeLaneOverrideSet(Id, timerId, lane, tuning));
        }
    }

    public void ClearNaeTimeNodeLaneOverride(Guid timerId, byte lane)
    {
        ThrowIfNotUsable();
        if (_naeTimeNodeLaneOverrides.ContainsKey((timerId, lane)))
        {
            Raise(new TuningProfileNaeTimeNodeLaneOverrideCleared(Id, timerId, lane));
        }
    }

    public void SetImmersionRCLapRFLaneOverride(Guid timerId, byte lane, ImmersionRCLapRFLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyLapRFLane)
        {
            ClearImmersionRCLapRFLaneOverride(timerId, lane);
        }
        else if (!_immersionRCLapRFLaneOverrides.TryGetValue((timerId, lane), out ImmersionRCLapRFLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileImmersionRCLapRFLaneOverrideSet(Id, timerId, lane, tuning));
        }
    }

    public void ClearImmersionRCLapRFLaneOverride(Guid timerId, byte lane)
    {
        ThrowIfNotUsable();
        if (_immersionRCLapRFLaneOverrides.ContainsKey((timerId, lane)))
        {
            Raise(new TuningProfileImmersionRCLapRFLaneOverrideCleared(Id, timerId, lane));
        }
    }

    public void SetNaeTimeNodePilotOverride(Guid pilotId, NaeTimeNodeLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyNodeLane)
        {
            ClearNaeTimeNodePilotOverride(pilotId);
        }
        else if (!_naeTimeNodePilotOverrides.TryGetValue(pilotId, out NaeTimeNodeLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileNaeTimeNodePilotOverrideSet(Id, pilotId, tuning));
        }
    }

    public void ClearNaeTimeNodePilotOverride(Guid pilotId)
    {
        ThrowIfNotUsable();
        if (_naeTimeNodePilotOverrides.ContainsKey(pilotId))
        {
            Raise(new TuningProfileNaeTimeNodePilotOverrideCleared(Id, pilotId));
        }
    }

    public void SetImmersionRCLapRFPilotOverride(Guid pilotId, ImmersionRCLapRFLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyLapRFLane)
        {
            ClearImmersionRCLapRFPilotOverride(pilotId);
        }
        else if (!_immersionRCLapRFPilotOverrides.TryGetValue(pilotId, out ImmersionRCLapRFLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileImmersionRCLapRFPilotOverrideSet(Id, pilotId, tuning));
        }
    }

    public void ClearImmersionRCLapRFPilotOverride(Guid pilotId)
    {
        ThrowIfNotUsable();
        if (_immersionRCLapRFPilotOverrides.ContainsKey(pilotId))
        {
            Raise(new TuningProfileImmersionRCLapRFPilotOverrideCleared(Id, pilotId));
        }
    }

    public void SetFPVGateLaneDefaults(FPVGateLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning != _fpvGateLaneDefaults)
        {
            Raise(new TuningProfileFPVGateLaneDefaultsSet(Id, tuning));
        }
    }

    public void SetFPVGateLaneOverride(Guid timerId, byte lane, FPVGateLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyFPVGateLane)
        {
            ClearFPVGateLaneOverride(timerId, lane);
        }
        else if (!_fpvGateLaneOverrides.TryGetValue((timerId, lane), out FPVGateLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileFPVGateLaneOverrideSet(Id, timerId, lane, tuning));
        }
    }

    public void ClearFPVGateLaneOverride(Guid timerId, byte lane)
    {
        ThrowIfNotUsable();
        if (_fpvGateLaneOverrides.ContainsKey((timerId, lane)))
        {
            Raise(new TuningProfileFPVGateLaneOverrideCleared(Id, timerId, lane));
        }
    }

    public void SetFPVGatePilotOverride(Guid pilotId, FPVGateLaneTuning tuning)
    {
        ThrowIfNotUsable();
        if (tuning == _emptyFPVGateLane)
        {
            ClearFPVGatePilotOverride(pilotId);
        }
        else if (!_fpvGatePilotOverrides.TryGetValue(pilotId, out FPVGateLaneTuning? existing) || existing != tuning)
        {
            Raise(new TuningProfileFPVGatePilotOverrideSet(Id, pilotId, tuning));
        }
    }

    public void ClearFPVGatePilotOverride(Guid pilotId)
    {
        ThrowIfNotUsable();
        if (_fpvGatePilotOverrides.ContainsKey(pilotId))
        {
            Raise(new TuningProfileFPVGatePilotOverrideCleared(Id, pilotId));
        }
    }

    /// <summary>Sets everything set in this profile in <paramref name="copy"/>, a newly created profile.</summary>
    public void CopyInto(TuningProfile copy)
    {
        ThrowIfNotUsable();

        copy.SetNaeTimeNodeDefaults(_naeTimeNodeDefaults);
        copy.SetNaeTimeNodeLaneDefaults(_naeTimeNodeLaneDefaults);
        copy.SetImmersionRCLapRFLaneDefaults(_immersionRCLapRFLaneDefaults);

        foreach ((Guid timerId, NaeTimeNodeTuning tuning) in _naeTimeNodeOverrides)
        {
            copy.SetNaeTimeNodeOverride(timerId, tuning);
        }
        foreach (((Guid timerId, byte lane), NaeTimeNodeLaneTuning tuning) in _naeTimeNodeLaneOverrides)
        {
            copy.SetNaeTimeNodeLaneOverride(timerId, lane, tuning);
        }
        foreach (((Guid timerId, byte lane), ImmersionRCLapRFLaneTuning tuning) in _immersionRCLapRFLaneOverrides)
        {
            copy.SetImmersionRCLapRFLaneOverride(timerId, lane, tuning);
        }
        foreach ((Guid pilotId, NaeTimeNodeLaneTuning tuning) in _naeTimeNodePilotOverrides)
        {
            copy.SetNaeTimeNodePilotOverride(pilotId, tuning);
        }
        foreach ((Guid pilotId, ImmersionRCLapRFLaneTuning tuning) in _immersionRCLapRFPilotOverrides)
        {
            copy.SetImmersionRCLapRFPilotOverride(pilotId, tuning);
        }

        copy.SetFPVGateLaneDefaults(_fpvGateLaneDefaults);
        foreach (((Guid timerId, byte lane), FPVGateLaneTuning tuning) in _fpvGateLaneOverrides)
        {
            copy.SetFPVGateLaneOverride(timerId, lane, tuning);
        }
        foreach ((Guid pilotId, FPVGateLaneTuning tuning) in _fpvGatePilotOverrides)
        {
            copy.SetFPVGatePilotOverride(pilotId, tuning);
        }
    }
}
