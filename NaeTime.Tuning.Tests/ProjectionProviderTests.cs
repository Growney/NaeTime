using EventDbLite.Abstractions;
using NaeTime.Command;
using NaeTime.Query.Abstractions.Projections;
using NaeTime.Query.Projections;

namespace NaeTime.Tuning.Tests;

/// <summary>Reactions and queries build their own copy of a projection, even one registered as a live singleton.</summary>
public class ProjectionProviderTests
{
    /// <summary>Services with the node projection registered as a live singleton.</summary>
    private sealed class LiveProjectionServices : IServiceProvider
    {
        public INaeTimeNodeProjection Live { get; } = new NaeTimeNodeProjection();

        public object? GetService(Type serviceType) => serviceType == typeof(INaeTimeNodeProjection) ? Live : null;
    }

    private readonly EventStoreFixture _events = new();
    private readonly LiveProjectionServices _services = new();
    private readonly Guid _timer = Guid.NewGuid();

    [Fact]
    public async Task A_cloned_projection_is_a_new_one_and_the_live_one_is_left_alone()
    {
        await new NaeTimeNodeCommandHandler(_events.Repository).RegisterNetworkNode(_timer, "Node", "localhost", 80, 1);

        PulledAllStreamProjection<INaeTimeNodeProjection> pulled = await _events.ProjectionProvider(_services).CloneOrPull<INaeTimeNodeProjection>(null);

        Assert.NotSame(_services.Live, pulled.Object);
        Assert.IsType<NaeTimeNodeProjection>(pulled.Object);
        Assert.NotNull(pulled.Object.GetNetworkNaeTimeNode(_timer));
        Assert.Empty(_services.Live.GetAllNaeTimeNodes());
    }

    [Fact]
    public void A_created_projection_is_a_new_one()
    {
        INaeTimeNodeProjection created = _events.ProjectionProvider(_services).CreateInstance<INaeTimeNodeProjection>();

        Assert.NotSame(_services.Live, created);
        Assert.IsType<NaeTimeNodeProjection>(created);
    }
}
