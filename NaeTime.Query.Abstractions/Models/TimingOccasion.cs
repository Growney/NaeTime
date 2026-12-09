namespace NaeTime.Query.Abstractions.Models;

public record OpenPracticePilotPackEnd(Guid Id, Guid SessionId, Guid PilotId, DateTime UtcTime) : ITimingOccasion;
