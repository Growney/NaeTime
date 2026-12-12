using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions.Projections;

public interface ITuningProfileProjection
{
    IEnumerable<TuningProfileSummary> GetProfiles();
    TuningProfile? GetProfile(Guid id);
    TuningProfile? GetActiveProfile();
}
