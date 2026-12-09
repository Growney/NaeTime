using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Command.Abstractions;
using NaeTime.Command.Aggregates;
using System.Numerics;
using System.Xml.Linq;

namespace NaeTime.Command;
public class NaeTimeNodeCommandHandler(IAggregateRepository repository) : INaeTimeNodeCommandHandler
{
    private readonly IAggregateRepository _repository = repository;

    public Task RegisterSerialEsp32Node(Guid id, string name, string port, byte lanes) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = _repository.CreateNew<NaeTimeNode>(() => new NaeTimeNode(id, name, port, lanes));
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task ChangeSerialEsp32Configuration(Guid id, string port) => ConcurrencyException.Retry(async () =>
    {
        // reuse existing reconfigure serial implementation
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.ReconfigureSerialNode(port);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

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

    public Task ReconfigureNetworkDevice(Guid id, string host, ushort port) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.ReconfigureNetworkNode(host, port);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task RequestLaneStatus(Guid id, byte lane, bool isEnabled) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLaneStatus(isEnabled);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLaneStatus(Guid id, byte lane, bool isEnabled) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.ConfirmLaneStatus(isEnabled);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task RequestLaneFrequency(Guid id, byte lane, byte? bandId, int frequencyInMHz) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLaneFrequency(bandId, frequencyInMHz);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLaneFrequencyTuned(Guid id, byte lane, byte? bandId, int frequencyInMHz) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.ConfirmLaneFrequencyTuned(bandId, frequencyInMHz);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task RequestLaneEntryThreshold(Guid id, byte lane, ushort threshold) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLaneEntryThreshold(threshold);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLaneEntryThreshold(Guid id, byte lane, ushort threshold) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.ConfirmLaneEntryThresholdConfigured(threshold);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task RequestLaneExitThreshold(Guid id, byte lane, ushort threshold) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLaneExitThreshold(threshold);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLaneExitThreshold(Guid id, byte lane, ushort threshold) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.ConfirmLaneExitThresholdConfigured(threshold);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task RequestLanePassColour(Guid id, byte lane, uint colour) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLanePassColour(colour);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLanePassColour(Guid id, byte lane, uint colour) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.ConfirmLanePassColour(colour);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task FailLanePassColourConfiguration(Guid id, byte lane, uint colour, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.FailLanePassColourConfiguration(colour, reason);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    private static Events.Domain.NaeTimeNodeLaneDetectionSettings ToDomain(NodeDetectionSettings settings)
        => new(settings.IsAutomatic, settings.EntryPercent, settings.ExitPercent, settings.AcceptPercent, settings.TimingPercent, settings.MinimumPeakHeight, settings.PoweredMargin, settings.FlyingMovement, settings.MergeMilliseconds);

    private async Task UpdateLane(Guid id, byte lane, Action<NaeTimeNodeLane> update)
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        update(laneAggregate);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    }

    public Task RequestLaneDetection(Guid id, byte lane, NodeDetectionSettings settings)
    {
        string? error = settings.GetValidationError();
        if (error != null)
        {
            throw new ArgumentException(error, nameof(settings));
        }
        return ConcurrencyException.Retry(() => UpdateLane(id, lane, x => x.RequestLaneDetection(ToDomain(settings))));
    }

    public Task ConfirmLaneDetection(Guid id, byte lane, NodeDetectionSettings settings)
        => ConcurrencyException.Retry(() => UpdateLane(id, lane, x => x.ConfirmLaneDetection(ToDomain(settings))));

    public Task FailLaneDetectionConfiguration(Guid id, byte lane, NodeDetectionSettings settings, string reason)
        => ConcurrencyException.Retry(() => UpdateLane(id, lane, x => x.FailLaneDetectionConfiguration(ToDomain(settings), reason)));

    public Task RequestLaneDetectionReset(Guid id, byte lane)
        => ConcurrencyException.Retry(() => UpdateLane(id, lane, x => x.RequestLearningReset()));

    public Task FailLaneStatusConfiguration(Guid id, byte lane, bool desiredStatus, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.FailLaneStatusConfiguration(desiredStatus, reason);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task FailLaneFrequencyTuning(Guid id, byte lane, byte? bandId, int frequencyInMHz, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.FailLaneFrequencyTuning(bandId, frequencyInMHz, reason);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task FailLaneEntryThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.FailLaneEntryThresholdConfiguration(threshold, reason);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task FailLaneExitThresholdConfiguration(Guid id, byte lane, ushort threshold, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.FailLaneExitThresholdConfiguration(threshold, reason);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task RequestAdcAttenuation(Guid id, byte attenuation) => ConcurrencyException.Retry(async () =>
    {
        if (attenuation > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(attenuation), "Attenuation must be between 0 and 3");
        }

        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.RequestAdcAttenuation(attenuation);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task ConfirmAdcAttenuation(Guid id, byte attenuation) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.ConfirmAdcAttenuation(attenuation);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task FailAdcAttenuationConfiguration(Guid id, byte attenuation, string reason) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.FailAdcAttenuationConfiguration(attenuation, reason);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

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

    public Task MarkAsConnected(Guid id) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.MarkAsConnected();
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task MarkAsDisconnected(Guid id) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.MarkAsDisconnected();
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task RenameDevice(Guid id, string name) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNode aggregate = await _repository.Get<NaeTimeNode, Guid>(id).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        aggregate.RenameDevice(name);
        await _repository.Save<NaeTimeNode, Guid>(aggregate).ConfigureAwait(false);
    });

    public Task SetupLaneForSession(Guid id, byte lane, bool isEnabled, byte? bandId, int frequencyInMHz) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(id, lane)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(id));
        laneAggregate.RequestLaneStatus(isEnabled);
        laneAggregate.RequestLaneFrequency(bandId, frequencyInMHz);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });

    public Task ConfirmLaneSetup(Guid timerId, byte laneId, bool isEnabled, byte? bandId, int frequencyInMHz, ushort entryThreshold, ushort exitThreshold) => ConcurrencyException.Retry(async () =>
    {
        NaeTimeNodeLane laneAggregate = await _repository.Get<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(new NaeTimeNodeLane.NaeTimeNodeLaneId(timerId, laneId)).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(laneId));
        laneAggregate.ConfirmLaneStatus(isEnabled);
        laneAggregate.ConfirmLaneFrequencyTuned(bandId, frequencyInMHz);
        laneAggregate.ConfirmLaneEntryThresholdConfigured(entryThreshold);
        laneAggregate.ConfirmLaneExitThresholdConfigured(exitThreshold);
        await _repository.Save<NaeTimeNodeLane, NaeTimeNodeLane.NaeTimeNodeLaneId>(laneAggregate).ConfigureAwait(false);
    });
}
