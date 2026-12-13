using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions.Projections;

public interface IFPVGateProjection
{
    NetworkFPVGate? GetNetworkFPVGate(Guid id);
    IEnumerable<NetworkFPVGate> GetAllFPVGates();
    FPVGateLane? GetFPVGateLane(Guid timerId, byte laneId);
}
