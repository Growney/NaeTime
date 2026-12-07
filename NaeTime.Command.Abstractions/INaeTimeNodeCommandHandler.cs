using System.Net;

namespace NaeTime.Command.Abstractions;
public interface INaeTimeNodeCommandHandler
{
    public Task RegisterSerialEsp32Node(Guid id, string name, string port, byte lanes);
    public Task ChangeSerialEsp32Configuration(Guid id, string port);

    public Task RegisterNetworkNode(Guid id, string name, IPAddress address, ushort port, byte lanes);
    public Task ReconfigureNetworkDevice(Guid id, IPAddress address, ushort port);

    public Task RenameDevice(Guid id, string name);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz);

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled);
    public Task ConfirmLaneStatus(Guid id, byte lane, bool isEnabled);

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz);
    public Task ConfirmLaneFrequencyTuned(Guid id, byte lane, byte? bandId, int frequencyInMHz);

    public Task RequestLaneEntryThreshold(Guid id, byte lane, ushort threshold);
    public Task ConfirmLaneEntryThreshold(Guid id, byte lane, ushort threshold);

    public Task RequestLaneExitThreshold(Guid id, byte lane, ushort threshold);
    public Task ConfirmLaneExitThreshold(Guid id, byte lane, ushort threshold);

    /// <param name="colour">0xRRGGBB colour flashed on a pass, 0 for no flash.</param>
    public Task RequestLanePassColour(Guid id, byte lane, uint colour);
    public Task ConfirmLanePassColour(Guid id, byte lane, uint colour);
    public Task FailLanePassColourConfiguration(Guid id, byte lane, uint colour, string reason);

    /// <param name="attenuation">Attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.</param>
    public Task RequestAdcAttenuation(Guid id, byte attenuation);
    public Task ConfirmAdcAttenuation(Guid id, byte attenuation);
    public Task FailAdcAttenuationConfiguration(Guid id, byte attenuation, string reason);

    public Task FailLaneStatusConfiguration(Guid id, byte lane, bool desiredStatus, string reason);
    public Task FailLaneFrequencyTuning(Guid id, byte lane, byte? bandId, int frequencyInMHz, string reason);
    public Task FailLaneEntryThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason);
    public Task FailLaneExitThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason);

    public Task MarkAsConnected(Guid id);
    public Task MarkAsDisconnected(Guid id);
    public Task ConfirmLaneSetup(Guid timerId, byte laneId, bool isEnabled, byte? bandId, int frequencyInMHz, ushort entryThreshold, ushort exitThreshold);
}
