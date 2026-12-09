using ImmersionRC.LapRF.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.ImmersionRC.Abstractions;
using System.Net;

namespace NaeTime.Hardware.ImmersionRC;
internal class LapRFConnectionFactory : ILapRFConnectionFactory
{
    private readonly ILapRFCommunicationFactory _communicationFactory;
    private readonly ILapRFProtocolFactory _protocolFactory;
    private readonly IReferenceClock _clock;
    private readonly ClockSyncMonitor _clockSyncMonitor;
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly IImmersionRCLapRFCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;

    public LapRFConnectionFactory(ILapRFCommunicationFactory communicationFactory, ILapRFProtocolFactory protocolFactory, IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, IDetectionCommandHandler detectionCommandHandler, IImmersionRCLapRFCommandHandler commandHandler, IRssiChannel rssiChannel)
    {
        _detectionCommandHandler = detectionCommandHandler;
        _commandHandler = commandHandler;
        _communicationFactory = communicationFactory ?? throw new ArgumentNullException(nameof(communicationFactory));
        _protocolFactory = protocolFactory ?? throw new ArgumentNullException(nameof(protocolFactory));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _clockSyncMonitor = clockSyncMonitor ?? throw new ArgumentNullException(nameof(clockSyncMonitor));
        _rssiChannel = rssiChannel;
    }

    public ILapRFConnection CreateEthernetConnection(Guid timerId, IPAddress address, ushort port)
    {
        ILapRFCommunication communication = _communicationFactory.CreateEthernetCommunication(address, port);
        // Records are stamped on the reference clock as they arrive, so the LapRF's clock can be synchronised to it.
        ILapRFProtocol protocol = _protocolFactory.Create(communication, () => _clock.UtcNow);
        return new LapRFConnection(timerId, _clock, _clockSyncMonitor, communication, protocol, _detectionCommandHandler, _commandHandler, _rssiChannel);
    }
}
