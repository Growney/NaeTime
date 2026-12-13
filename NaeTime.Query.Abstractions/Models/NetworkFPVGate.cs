namespace NaeTime.Query.Abstractions.Models;

/// <summary>An FPVGate, timed through the RotorHazard interface in its firmware. Each of its receiver nodes is a lane.</summary>
/// <param name="Host">IP address or domain name of the gate.</param>
public record NetworkFPVGate(Guid Id, string Name, bool IsConnected, FPVGateLane[] Lanes, string Host, ushort Port);
