namespace NaeTime.Query.Abstractions.Models;

public interface ITimingOccasion
{
    /// <summary>When it happened, on the server's reference clock.</summary>
    public DateTime UtcTime { get; }
}
