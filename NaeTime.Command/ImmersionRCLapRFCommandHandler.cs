using EventDbLite.Abstractions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using System.Net;
using Domain = NaeTime.Events.Domain;

namespace NaeTime.Command;
public class ImmersionRCLapRFCommandHandler(IAggregateRepository repository) : IImmersionRCLapRFCommandHandler
{
    private readonly IAggregateRepository _repository = repository;

    private Task UpdateLapRF(Guid id, Action<ImmersionRCLapRF> update)
        => _repository.Update<ImmersionRCLapRF, Guid>(id, update);

    private Task UpdateLane(Guid id, byte lane, Action<ImmersionRCLapRFLane> update)
        => _repository.Update<ImmersionRCLapRFLane, ImmersionRCLapRFLane.ImmersionRCLapRFLaneId>(new ImmersionRCLapRFLane.ImmersionRCLapRFLaneId(id, lane), update);

    private static Domain.ImmersionRCLapRFLaneSettings ToDomain(LapRFLaneSettings settings)
        => new(settings.IsEnabled,
            settings.Frequency is LaneFrequency frequency ? new Domain.TimerLaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            settings.Gain,
            settings.Threshold);

    public async Task RegisterNetworkLapRF8Channel(Guid id, string name, IPAddress address, ushort port)
    {
        byte lanes = 8;

        for (byte i = 0; i < lanes; i++)
        {
            ImmersionRCLapRFLane laneAggregate = _repository.CreateNew<ImmersionRCLapRFLane>(() => new ImmersionRCLapRFLane(id, i));
            await _repository.Save<ImmersionRCLapRFLane, ImmersionRCLapRFLane.ImmersionRCLapRFLaneId>(laneAggregate).ConfigureAwait(false);
        }

        ImmersionRCLapRF aggregate = _repository.CreateNew<ImmersionRCLapRF>(() => new ImmersionRCLapRF(id, name, address, port, lanes));
        await _repository.Save<ImmersionRCLapRF, Guid>(aggregate).ConfigureAwait(false);
    }

    public Task ReconfigureNetworkDevice(Guid id, IPAddress address, ushort port) => UpdateLapRF(id, x => x.ConfigureNetwork(address, port));

    public Task RenameDevice(Guid id, string name) => UpdateLapRF(id, x => x.Rename(name));

    public Task MarkAsConnected(Guid id) => UpdateLapRF(id, x => x.MarkAsConnected());

    public Task MarkAsDisconnected(Guid id) => UpdateLapRF(id, x => x.MarkAsDisconnected());

    public Task RequestLaneSettings(Guid id, byte lane, LapRFLaneSettings settings)
        => UpdateLane(id, lane, x => x.RequestSettings(ToDomain(settings)));

    public Task ConfirmLaneSettings(Guid id, byte lane, LapRFLaneSettings settings)
        => UpdateLane(id, lane, x => x.ConfirmSettings(ToDomain(settings)));

    public Task FailLaneSettings(Guid id, byte lane, LapRFLaneSettings settings, string reason)
        => UpdateLane(id, lane, x => x.FailSettings(ToDomain(settings), reason));

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled, Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled));

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneGain(Guid id, byte lane, ushort gain)
        => RequestLaneSettings(id, lane, new(Gain: gain));

    public Task RequestLaneThreshold(Guid id, byte lane, float threshold)
        => RequestLaneSettings(id, lane, new(Threshold: threshold));
}
