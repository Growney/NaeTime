namespace NaeTime.Command.Abstractions;
public interface INaeTimeNodeCommandHandler
{
    public Task RegisterSerialEsp32Node(Guid id, string name, string port, byte lanes);
    public Task ChangeSerialEsp32Configuration(Guid id, string port);

    /// <param name="host">IP address or domain name of the node, see <see cref="NetworkHost"/>.</param>
    public Task RegisterNetworkNode(Guid id, string name, string host, ushort port, byte lanes);
    /// <param name="host">IP address or domain name of the node, see <see cref="NetworkHost"/>.</param>
    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port);

    public Task RenameDevice(Guid id, string name);

    /// <summary>Asks for the settings given on a lane. Settings that aren't given stay as they were asked for before.</summary>
    public Task RequestLaneSettings(Guid id, byte lane, NodeLaneSettings settings);
    /// <summary>The node has the settings given on a lane. Settings that aren't given stay as they were confirmed before.</summary>
    public Task ConfirmLaneSettings(Guid id, byte lane, NodeLaneSettings settings);
    /// <summary>The settings given couldn't be set on a lane.</summary>
    public Task FailLaneSettings(Guid id, byte lane, NodeLaneSettings settings, string reason);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz);
    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled);
    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz);
    public Task RequestLaneEntryThreshold(Guid id, byte lane, ushort threshold);
    public Task RequestLaneExitThreshold(Guid id, byte lane, ushort threshold);
    /// <param name="colour">0xRRGGBB colour flashed on a pass, 0 for no flash.</param>
    public Task RequestLanePassColour(Guid id, byte lane, uint colour);
    public Task RequestLaneDetection(Guid id, byte lane, NodeDetectionSettings settings);

    /// <summary>
    /// Asks the node to forget what it has learned about the lane (empty channel level, floor, typical pass height) and start again.
    /// </summary>
    public Task RequestLaneDetectionReset(Guid id, byte lane);

    /// <param name="attenuation">Attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.</param>
    public Task RequestAdcAttenuation(Guid id, byte attenuation);
    public Task ConfirmAdcAttenuation(Guid id, byte attenuation);
    public Task FailAdcAttenuationConfiguration(Guid id, byte attenuation, string reason);

    /// <summary>
    /// Updates the node's lane count to what the hardware reported, adding any lanes that are new.
    /// </summary>
    public Task ConfirmLaneCount(Guid id, byte lanes);

    public Task MarkAsConnected(Guid id);
    public Task MarkAsDisconnected(Guid id);
}
