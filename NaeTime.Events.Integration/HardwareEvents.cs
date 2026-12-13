using System;
using NaeTime.Events.Integration.Models;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Events.Integration;

public record ELRSBackpackInterfaceConfigured(Guid Id, string Name, string ComPort);
public record ImmersionRCLapRFInterfaceConfigured(Guid Id, string Name, string IPAddress, ushort Port);
public record NaeTimeNodeInterfaceConfigured(Guid Id, string Name, string Host, ushort Port);
public record FPVGateInterfaceConfigured(Guid Id, string Name, string Host, ushort Port);

public record TimerConnectionStatusChanged(Guid TimerId, bool IsConnected);
public record TimerLaneStatusChanged(Guid TimerId, byte Lane, TimerLaneStatus Status);
