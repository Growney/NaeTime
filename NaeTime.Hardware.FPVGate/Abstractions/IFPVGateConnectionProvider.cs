namespace NaeTime.Hardware.FPVGate.Abstractions;

public interface IFPVGateConnectionProvider
{
    IFPVGateConnection? GetConnection(Guid timerId);
    void SetConnection(Guid timerId, IFPVGateConnection connection);
    void RemoveConnection(Guid timerId);
}
