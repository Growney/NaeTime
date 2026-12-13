using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.FPVGate.Abstractions;

namespace NaeTime.Hardware.FPVGate;

internal class FPVGateConnectionFactory(IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, IDetectionCommandHandler detectionCommandHandler, IFPVGateCommandHandler commandHandler,
    IRssiChannel rssiChannel, ILoggerFactory loggerFactory) : IFPVGateConnectionFactory
{
    public IFPVGateConnection CreateNetworkConnection(Guid timerId, string host, ushort port)
        => new FPVGateConnection(timerId, host, port, clock, clockSyncMonitor, detectionCommandHandler, commandHandler, rssiChannel, loggerFactory.CreateLogger<FPVGateConnection>());
}
