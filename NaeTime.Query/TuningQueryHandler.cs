using EventDbLite.Abstractions;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using NaeTime.Query.Abstractions.Projections;

namespace NaeTime.Query;

public class TuningQueryHandler(IProjectionProvider projectionProvider) : ITuningQueryHandler
{
    private readonly IProjectionProvider _projectionProvider = projectionProvider;

    public Task<IEnumerable<TuningProfileSummary>> GetProfiles() =>
        _projectionProvider.ClonePullReadPushAsync<IEnumerable<TuningProfileSummary>, ITuningProfileProjection>(x => x.GetProfiles());

    public Task<TuningProfile?> GetProfile(Guid id) =>
        _projectionProvider.ClonePullReadPushAsync<TuningProfile?, ITuningProfileProjection>(x => x.GetProfile(id));

    public Task<TuningProfile?> GetActiveProfile() =>
        _projectionProvider.ClonePullReadPushAsync<TuningProfile?, ITuningProfileProjection>(x => x.GetActiveProfile());
}
