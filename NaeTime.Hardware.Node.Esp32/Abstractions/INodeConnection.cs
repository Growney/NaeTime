using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Hardware.Node.Esp32.Abstractions;

public interface INodeConnection
{
    bool IsConnected { get; }

    ValueTask<bool> SetLaneEnabled(byte Lane, bool isEnabled);
    ValueTask<bool> SetLaneEntryThreshold(byte Lane, ushort threshold);
    ValueTask<bool> SetLaneExitThreshold(byte Lane, ushort threshold);
    ValueTask<bool> SetLaneRadioFrequency(byte Lane,byte? bandId, int frequencyInMhz);
    ValueTask<bool> SetLanePassColour(byte Lane, byte red, byte green, byte blue, ushort flashDurationMs);
    ValueTask<bool> SetAdcAttenuation(byte attenuation);
    Task Start();
    Task Stop();

    Task<NaeTimeNodeConfiguration?> GetNodeConfiguration();
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetAllLaneConfigurations();
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(IEnumerable<byte> lanes);
    Task<IEnumerable<NaeTimeNodeLaneConfiguration>> GetLaneConfigurations(params byte[] lanes);
}