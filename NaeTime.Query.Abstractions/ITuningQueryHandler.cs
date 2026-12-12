using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions;

public interface ITuningQueryHandler
{
    Task<IEnumerable<TuningProfileSummary>> GetProfiles();
    Task<TuningProfile?> GetProfile(Guid id);
    /// <summary>The profile applied to the timers, or null if none is.</summary>
    Task<TuningProfile?> GetActiveProfile();
}
