using NaeTime.Hardware.FPVGate.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Hardware.FPVGate;

internal class FPVGateConnectionProvider : IFPVGateConnectionProvider
{
    private readonly ConcurrentDictionary<Guid, IFPVGateConnection> _connections = new();

    public IFPVGateConnection? GetConnection(Guid timerId) => _connections.TryGetValue(timerId, out IFPVGateConnection? connection) ? connection : null;

    public void SetConnection(Guid timerId, IFPVGateConnection connection) => _connections[timerId] = connection;

    public void RemoveConnection(Guid timerId) => _connections.TryRemove(timerId, out _);
}
