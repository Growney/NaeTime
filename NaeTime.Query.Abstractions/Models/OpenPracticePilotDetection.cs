namespace NaeTime.Query.Abstractions.Models;
public record OpenPracticePilotDetection(Guid Id, Guid SessionId, Guid PilotId, byte OrdinalPosition, ulong? HardwareTime, uint? ClockEpoch, DateTime UtcTime);
