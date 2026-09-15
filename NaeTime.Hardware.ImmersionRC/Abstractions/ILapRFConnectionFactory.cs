using System.Net;

namespace NaeTime.Hardware.ImmersionRC.Abstractions;
public interface ILapRFConnectionFactory
{
    ILapRFConnection CreateEthernetConnection(Guid timerId, IPAddress address, ushort port);
}
