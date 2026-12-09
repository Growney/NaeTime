using EventDbLite.Aggregates;
using NaeTime.Events.Domain;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Command.Aggregates;

public class Detection : AggregateRoot<Guid>
{
    private Guid? _overriddenSessionId;
    private Guid? _overriddenPilotId;
    // Unknown until first set: the projection decides a new detection's validity (e.g. from its lane being enabled), so the first change must always be raised.
    private bool? _isValid;
    private bool _canBeMoved = false;
    public Detection()
    {

    }
    public Detection(Guid id, Guid timerId, byte laneId, ulong hardwareTime, uint? clockEpoch, DateTime utcTime, TimeSpan? timeUncertainty)
    {
        Raise(new HardwareDetectionOccured(id, timerId, laneId, hardwareTime, clockEpoch, utcTime, timeUncertainty));
    }
    public Detection(Guid id, Guid timerId, byte laneId, DateTime utcTime, ulong? hardwareTime = null, uint? clockEpoch = null)
    {
        Raise(new DetectionManuallyTriggered(id, timerId, laneId, utcTime, hardwareTime, hardwareTime.HasValue ? clockEpoch : null));
    }

    private void When(HardwareDetectionOccured detection)
    {
        Id = detection.Id;
    }
    private void When(DetectionManuallyTriggered detection)
    {
        Id = detection.Id;
        _canBeMoved = true;
    }

    public void OverrideSession(Guid sessionId)
    {
        if (_overriddenSessionId == sessionId)
        {
            return;
        }

        Raise(new DetectionSessionOverridden(Id, sessionId));
    }
    private void When(DetectionSessionOverridden overridden)
    {
        _overriddenSessionId = overridden.SessionId;
    }

    public void OverridePilot(Guid pilotId)
    {
        if (_overriddenPilotId == pilotId)
        {
            return;
        }

        Raise(new DetectionPilotOverridden(Id, pilotId));
    }

    private void When(DetectionPilotOverridden overridden)
    {
        _overriddenPilotId = overridden.PilotId;
    }

    public void SetStatus(bool isValid)
    {
        if (_isValid == isValid)
        {
            return;
        }

        Raise(new DetectionStatusSet(Id, isValid));
    }

    private void When(DetectionStatusSet statusSet)
    {
        _isValid = statusSet.IsValid;
    }

    public void Move(DateTime utcTime)
    {
        if (!_canBeMoved)
        {
            throw new InvalidOperationException("Detection cannot be moved");
        }

        Raise(new DetectionMoved(Id, utcTime));
    }
}
