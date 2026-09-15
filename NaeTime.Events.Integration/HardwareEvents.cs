using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Events.Integration;

public record ELRSBackpackInterfaceConfigured(Guid Id, string Name, string ComPort);
public record ImmersionRCLapRFInterfaceConfigured(Guid Id, string Name, string IPAddress, ushort Port);
public record NaeTimeNodeInterfaceConfigured(Guid Id, string Name, string IPAddress, ushort Port);
