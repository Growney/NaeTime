namespace NaeTime.Hardware.FPVGate.Abstractions;

public interface IFPVGateConnectionFactory
{
    /// <param name="host">IP address or domain name of the gate.</param>
    IFPVGateConnection CreateNetworkConnection(Guid timerId, string host, ushort port);
}
