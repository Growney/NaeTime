using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using Domain = NaeTime.Events.Domain;

namespace NaeTime.Command;
public class NaeTimeNodeCommandHandler(IAggregateRepository repository) : INaeTimeNodeCommandHandler
{
    private readonly IAggregateRepository _repository = repository;

    private Task UpdateNode(Guid id, Action<NaeTimeNode> update)
        => _repository.Update<NaeTimeNode, Guid>(id, update);

    private Task UpdateLane(Guid id, byte lane, Action<NaeTimeNodeLane> update)
        => _repository.Update<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane), update);

    private static Domain.NaeTimeNodeLaneDetectionSettings ToDomain(NodeDetectionSettings settings)
        => new(settings.IsAutomatic, settings.EntryPercent, settings.ExitPercent, settings.AcceptPercent, settings.TimingPercent, settings.MinimumPeakHeight, settings.PoweredMargin, settings.FlyingMovement, settings.MergeMilliseconds);

    private static Domain.NaeTimeNodeLaneSettings ToDomain(NodeLaneSettings settings)
        => new(settings.IsEnabled,
            settings.Frequency is LaneFrequency frequency ? new Domain.TimerLaneFrequency(frequency.BandId, frequency.FrequencyInMHz) : null,
            settings.EntryThreshold,
            settings.ExitThreshold,
            settings.PassColour,
            settings.Detection is NodeDetectionSettings detection ? ToDomain(detection) : null);

    public Task RegisterSerialEsp32Node(Guid id, string name, string port, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = _repository.CreateNew<NaeTimeNode>(() => new NaeTimeNode(id, name, port, lanes));
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    // reuse existing reconfigure serial implementation
    public Task ChangeSerialEsp32Configuration(Guid id, string port) => UpdateNode(id, x => x.ReconfigureSerialNode(port));

    public Task RegisterNetworkNode(Guid id, string name, string host, ushort port, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = _repository.CreateNew<NaeTimeNode>(() => new NaeTimeNode(id, name, host, port, lanes));

        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);

        for (byte i = 0; i < lanes; i++)
        {
            NaeTimeNodeLane laneAggregate = _repository.CreateNew<NaeTimeNodeLane>(() => new NaeTimeNodeLane(id, i));
            await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
        }
    });

    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port) => UpdateNode(id, x => x.ReconfigureNetworkNode(host, port));

    public Task RenameDevice(Guid id, string name) => UpdateNode(id, x => x.RenameDevice(name));

    public Task RequestLaneSettings(Guid id, byte lane, NodeLaneSettings settings)
    {
        string? error = settings.GetValidationError();
        if (error != null)
        {
            throw new ArgumentException(error, nameof(settings));
        }
        return UpdateLane(id, lane, x => x.RequestSettings(ToDomain(settings)));
    }

    public Task ConfirmLaneSettings(Guid id, byte lane, NodeLaneSettings settings)
        => UpdateLane(id, lane, x => x.ConfirmSettings(ToDomain(settings)));

    public Task FailLaneSettings(Guid id, byte lane, NodeLaneSettings settings, string reason)
        => UpdateLane(id, lane, x => x.FailSettings(ToDomain(settings), reason));

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled, Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled)
        => RequestLaneSettings(id, lane, new(IsEnabled: isEnabled));

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz)
        => RequestLaneSettings(id, lane, new(Frequency: new(bandId, frequencyInMHz)));

    public Task RequestLaneEntryThreshold(Guid id, byte lane, ushort threshold)
        => RequestLaneSettings(id, lane, new(EntryThreshold: threshold));

    public Task RequestLaneExitThreshold(Guid id, byte lane, ushort threshold)
        => RequestLaneSettings(id, lane, new(ExitThreshold: threshold));

    public Task RequestLanePassColour(Guid id, byte lane, uint colour)
        => RequestLaneSettings(id, lane, new(PassColour: colour));

    public Task RequestLaneDetection(Guid id, byte lane, NodeDetectionSettings settings)
        => RequestLaneSettings(id, lane, new(Detection: settings));

    public Task RequestLaneDetectionReset(Guid id, byte lane)
        => UpdateLane(id, lane, x => x.RequestLearningReset());

    public Task RequestAdcAttenuation(Guid id, byte attenuation)
    {
        if (attenuation > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(attenuation), "Attenuation must be between 0 and 3");
        }

        return UpdateNode(id, x => x.RequestAdcAttenuation(attenuation));
    }

    public Task ConfirmAdcAttenuation(Guid id, byte attenuation) => UpdateNode(id, x => x.ConfirmAdcAttenuation(attenuation));

    public Task FailAdcAttenuationConfiguration(Guid id, byte attenuation, string reason) => UpdateNode(id, x => x.FailAdcAttenuationConfiguration(attenuation, reason));

    public Task ConfirmLaneCount(Guid id, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        if (aggregate.ConfirmLaneCount(lanes))
        {
            await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
        }

        // Checked every time, so lanes are still created if an earlier attempt stopped part way.
        // Lanes that were removed keep their state, so it's still there if they come back.
        await EnsureLanesExist(id, lanes).ConfigureAwait(false);
    });

    private async Task EnsureLanesExist(Guid id, byte lanes)
    {
        for (byte i = 0; i < lanes; i++)
        {
            NaeTimeNodeLane.NaeTimeNodeLaneId laneId = new(id, i);
            if (await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneId).ConfigureAwait(false) != null)
            {
                continue;
            }

            NaeTimeNodeLane laneAggregate = _repository.CreateNew<NaeTimeNodeLane>(() => new NaeTimeNodeLane(id, i));
            await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
        }
    }

    public Task MarkAsConnected(Guid id) => UpdateNode(id, x => x.MarkAsConnected());

    public Task MarkAsDisconnected(Guid id) => UpdateNode(id, x => x.MarkAsDisconnected());
}
