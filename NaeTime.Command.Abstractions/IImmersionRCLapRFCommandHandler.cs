using System.Net;

namespace NaeTime.Command.Abstractions;
public interface IImmersionRCLapRFCommandHandler
{
    public Task RegisterNetworkLapRF8Channel(Guid id, string name, IPAddress address, ushort port);
    public Task ReconfigureNetworkDevice(Guid id, IPAddress address, ushort port);
    public Task RenameDevice(Guid id, string name);

    /// <summary>Asks for the settings given on a lane. Settings that aren't given stay as they were asked for before.</summary>
    public Task RequestLaneSettings(Guid id, byte lane, LapRFLaneSettings settings);
    /// <summary>The LapRF has the settings given on a lane. Settings that aren't given stay as they were confirmed before.</summary>
    public Task ConfirmLaneSettings(Guid id, byte lane, LapRFLaneSettings settings);
    /// <summary>The settings given couldn't be set on a lane.</summary>
    public Task FailLaneSettings(Guid id, byte lane, LapRFLaneSettings settings, string reason);

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz);
    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled);
    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz);
    public Task RequestLaneThreshold(Guid id, byte lane, float threshold);
    public Task RequestLaneGain(Guid id, byte lane, ushort gain);

    public Task MarkAsConnected(Guid id);
    public Task MarkAsDisconnected(Guid id);
}
