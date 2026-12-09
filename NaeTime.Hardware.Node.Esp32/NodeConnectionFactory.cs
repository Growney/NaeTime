using NaeTime.Command.Abstractions;
using NaeTime.Hardware.Abstractions;
using NaeTime.Hardware.Node.Esp32.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;
internal class NodeConnectionFactory : INodeConnectionFactory
{
    private readonly IReferenceClock _clock;
    private readonly ClockSyncMonitor _clockSyncMonitor;
    private readonly IDetectionCommandHandler _detectionCommandHandler;
    private readonly INaeTimeNodeCommandHandler _commandHandler;
    private readonly IRssiChannel _rssiChannel;

    public NodeConnectionFactory(IReferenceClock clock, ClockSyncMonitor clockSyncMonitor, IDetectionCommandHandler detectionCommandHandler, INaeTimeNodeCommandHandler commandHandler, IRssiChannel rssiChannel)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _clockSyncMonitor = clockSyncMonitor ?? throw new ArgumentNullException(nameof(clockSyncMonitor));
        _detectionCommandHandler = detectionCommandHandler;
        _commandHandler = commandHandler;
        _rssiChannel = rssiChannel;
    }

    public NodeConnection CreateSerialConnection(Guid timerId, string port) => Create(timerId, new NodeSerialCommunication(port));

    public NodeConnection CreateTcpConnection(Guid timerId, string host, ushort port) => Create(timerId, new NodeTCPCommunication(host, port));

    private NodeConnection Create(Guid timerId, INodeCommunication communication)
    {
        // The node sends its boot id with every clock reading, so restarts don't need to be guessed.
        INodeTimingProtocol timingProtocol = new NodeTimingProtocol(communication, _clock, new ClockSynchroniser(hasExplicitEpochs: true));
        INodeConfigurationProtocol configurationProtocol = new NodeConfigurationProtocol(communication);
        INodeProtocol protocol = new NodeProtocol(communication, timingProtocol, configurationProtocol, _clock);
        return new NodeConnection(timerId, _clock, _clockSyncMonitor, communication, protocol, _detectionCommandHandler, _commandHandler, _rssiChannel);
    }
}
