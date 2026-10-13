namespace NaeTime.Events.Integration.Channel;

public sealed record EventEnvelope(Type EventType, object Event, DateTimeOffset OccurredAtUtc);
