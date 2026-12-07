namespace NaeTime.Query.Abstractions.Models;

/// <param name="IsStatusSet">
/// The detection's validity was set (by a marshal, or when a missed pass was added) rather than decided automatically when it was
/// recorded. Race passes held after the race was done count once their validity has been set.
/// </param>
public record Detection(Guid Id, Guid? SessionId, Guid? TrackId, Guid? PilotId, Guid? TimerId, bool IsValid, byte Lane, ulong? HardwareTime, long SoftwareTime, DateTime UtcTime, bool IsStatusSet = false) : ITimingOccasion;
