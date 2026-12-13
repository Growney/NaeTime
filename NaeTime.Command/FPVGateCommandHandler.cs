using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using Domain = NaeTime.Events.Domain;

namespace NaeTime.Command;

public class FPVGateCommandHandler(IAggregateRepository repository) : IFPVGateCommandHandler
{
    private readonly IAggregateRepository _repository = repository;

    private Task UpdateGate(Guid id, Action<FPVGate> update)
        => _repository.Update<FPVGate, Guid>(id, update);

    private Task UpdateLane(Guid id, byte lane, Action<FPVGateLane> update)
        => _repository.Update<FPVGateLane, FPVGateLane.FPVGateLaneId>(new FPVGateLane.FPVGateLaneId(id, lane), update);

    private static Domain.FPVGateLaneSettings ToDomain(GateLaneSettings settings)
        => new(settings.IsEnabled,
            settings.Frequency is LaneFrequency frequency ? new Domain.TimerLaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            settings.EntryThreshold,
            settings.ExitThreshold);

    public Task RegisterNetworkGate(Guid id, string name, string host, ushort port, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        FPVGate aggregate = _repository.CreateNew<FPVGate>(() => new FPVGate(id, name, host, port, lanes));
        await _repository.Save<FPVGate, Guid>(aggregate).ConfigureAwait(false);

        await EnsureLanesExist(id, lanes).ConfigureAwait(false);
    });

    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port) => UpdateGate(id, x => x.ConfigureNetwork(host, port));

    public Task RenameDevice(Guid id, string name) => UpdateGate(id, x => x.Rename(name));

    public Task MarkAsConnected(Guid id) => UpdateGate(id, x => x.MarkAsConnected());

    public Task MarkAsDisconnected(Guid id) => UpdateGate(id, x => x.MarkAsDisconnected());

    public Task MarkConfigurationUnconfirmed(Guid id) => UpdateGate(id, x => x.MarkConfigurationUnconfirmed());

    public Task RequestLaneSettings(Guid id, byte lane, GateLaneSettings settings)
        => UpdateLane(id, lane, x => x.RequestSettings(ToDomain(settings)));

    public Task ConfirmLaneSettings(Guid id, byte lane, GateLaneSettings settings)
        => UpdateLane(id, lane, x => x.ConfirmSettings(ToDomain(settings)));

    public Task FailLaneSettings(Guid id, byte lane, GateLaneSettings settings, string reason)
        => UpdateLane(id, lane, x => x.FailSettings(ToDomain(settings), reason));

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled, Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled));

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneEntryThreshold(Guid id, byte lane, byte threshold)
        => RequestLaneSettings(id, lane, new(EntryThreshold: threshold));

    public Task RequestLaneExitThreshold(Guid id, byte lane, byte threshold)
        => RequestLaneSettings(id, lane, new(ExitThreshold: threshold));

    public Task ConfirmLaneCount(Guid id, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        FPVGate aggregate = await _repository.Get<FPVGate, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        if (aggregate.ConfirmLaneCount(lanes))
        {
            await _repository.Save<FPVGate, Guid>(aggregate).ConfigureAwait(false);
        }

        // Checked every time, so lanes are still created if an earlier attempt stopped part way.
        // Lanes that were removed keep their state, so it's still there if they come back.
        await EnsureLanesExist(id, lanes).ConfigureAwait(false);
    });

    private async Task EnsureLanesExist(Guid id, byte lanes)
    {
        for (byte i = 0; i < lanes; i++)
        {
            FPVGateLane.FPVGateLaneId laneId = new(id, i);
            if (await _repository.Get<FPVGateLane, FPVGateLane.FPVGateLaneId>(laneId).ConfigureAwait(false) != null)
            {
                continue;
            }

            FPVGateLane laneAggregate = _repository.CreateNew<FPVGateLane>(() => new FPVGateLane(id, i));
            await _repository.Save<FPVGateLane, FPVGateLane.FPVGateLaneId>(laneAggregate).ConfigureAwait(false);
        }
    }
}
