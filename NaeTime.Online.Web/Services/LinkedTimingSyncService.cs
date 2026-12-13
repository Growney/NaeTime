using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Events.Integration;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Web.Domain;
using System.Text.Json;

namespace NaeTime.Online.Web.Services;

/// <summary>
/// Applies the integration events a device syncs for a link, each exactly once and in the order it recorded them (see
/// <see cref="SyncedEventBatch"/>): each is handed to the link's aggregates, which record what actually changed as NaeTime Online's own
/// events. A snapshot is applied by making the aggregates match it.
/// </summary>
public class LinkedTimingSyncService(IAggregateRepository repository, LinkedTimingProjection timing, PilotDirectoryProjection pilots)
{
    /// <summary>A pilot matched to an online pilot that doesn't exist here is taken as not matched, rather than the batch refused.</summary>
    private object DropUnknownOnlinePilot(object @event)
        => @event is PilotDetailsChanged { OnlinePilotId: Guid onlinePilotId } details && pilots.GetPilot(onlinePilotId) == null
            ? details with { OnlinePilotId = null }
            : @event;

    // One batch at a time per link, so the device's batches are applied in the order it sent them. Links share a fixed set of locks
    // rather than one each, which would never be let go of.
    private readonly SemaphoreSlim[] _locks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <exception cref="ArgumentException">The batch isn't valid: nothing was applied.</exception>
    /// <exception cref="LinkOutOfStepException">The batch doesn't follow on from what's here, so the device needs to send a new snapshot.</exception>
    public async Task Apply(SessionLinkView link, SyncedEventBatch batch)
    {
        if (batch.Epoch == Guid.Empty)
        {
            throw new ArgumentException("This version of NaeTime can't sync to NaeTime Online. Update it to carry on syncing.");
        }
        if (batch.FirstSequence < 0 || (batch.IsSnapshot && batch.FirstSequence != 0))
        {
            throw new ArgumentException("A batch's events are numbered from 0, starting with the snapshot.");
        }
        int max = batch.IsSnapshot ? SyncedEventBatch.MaxSnapshotEvents : SyncedEventBatch.MaxEvents;
        if (batch.Events.Count > max)
        {
            throw new ArgumentException($"A {(batch.IsSnapshot ? "snapshot" : "batch")} can have at most {max} events.");
        }

        // Read and checked first, so a batch with one bad event changes nothing.
        List<object> events = batch.Events.Select(Read).Select(DropUnknownOnlinePilot).ToList();
        foreach (object @event in events)
        {
            if (GetSessionId(@event) is Guid sessionId && sessionId != link.ClientSessionId)
            {
                throw new ArgumentException("An event is about a session other than the linked one.");
            }
        }
        LinkedSessionSnapshot? snapshot = batch.IsSnapshot ? LinkedSessionSnapshot.From(events) : null;

        SemaphoreSlim gate = _locks[(link.LinkId.GetHashCode() & int.MaxValue) % _locks.Length];
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // Applying a batch again changes nothing it already changed, so a conflict just applies it again to what's there now.
            await ConcurrencyException.Retry(() => ApplyBatch(link, batch, events, snapshot)).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static object Read(SyncedEvent synced)
    {
        Type type = SyncedEventTypes.Find(synced.Type) ?? throw new ArgumentException($"{synced.Type} events aren't synced.");
        try
        {
            return synced.Data.Deserialize(type, JsonSerializerOptions.Web) ?? throw new ArgumentException($"A {synced.Type} event was empty.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"A {synced.Type} event couldn't be read: {ex.Message}");
        }
    }

    /// <summary>The session the event is about; null for one about a pilot, which may be shown in any session.</summary>
    private static Guid? GetSessionId(object @event) => @event switch
    {
        SessionDetailsChanged x => x.SessionId,
        SessionActivated x => x.SessionId,
        SessionDeactivated x => x.SessionId,
        SessionLaneChanged x => x.SessionId,
        SessionPilotAttended x => x.SessionId,
        SessionPilotLeft x => x.SessionId,
        RaceChanged x => x.SessionId,
        PilotDetectionRecorded x => x.SessionId,
        PilotDetectionChanged x => x.SessionId,
        PilotDetectionRemoved x => x.SessionId,
        PilotLapRecorded x => x.SessionId,
        PilotLapChanged x => x.SessionId,
        PilotLapRemoved x => x.SessionId,
        PilotTimingMomentsChanged x => x.SessionId,
        PilotsMostRecentDetectionChanged x => x.SessionId,
        PilotsMostRecentDetectionCleared x => x.SessionId,
        _ => null,
    };

    private async Task ApplyBatch(SessionLinkView link, SyncedEventBatch batch, IReadOnlyList<object> events, LinkedSessionSnapshot? snapshot)
    {
        LinkedSession? session = await repository.Get<LinkedSession, Guid>(link.LinkId).ConfigureAwait(false);
        if (session == null)
        {
            if (snapshot == null)
            {
                throw new LinkOutOfStepException("NaeTime Online hasn't had a snapshot of this session yet.");
            }
            // Saved on its own first, as it starts the link that the pilots' timing belongs to.
            await repository.Save<LinkedSession, Guid>(repository.CreateNew(() => new LinkedSession(link.LinkId, link.ClientSessionId))).ConfigureAwait(false);
            session = await repository.Get<LinkedSession, Guid>(link.LinkId).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The link's session wasn't saved.");
        }

        Dictionary<Guid, LinkedPilotTiming> pilots = [];
        async Task<LinkedPilotTiming> GetPilot(Guid pilotId)
        {
            if (!pilots.TryGetValue(pilotId, out LinkedPilotTiming? pilot))
            {
                pilot = await repository.Get<LinkedPilotTiming, Guid>(LinkedPilotTiming.GetId(link.LinkId, pilotId)).ConfigureAwait(false);
                if (pilot == null)
                {
                    if (timing.GetTimedPilots(link.LinkId).Count + pilots.Count >= LinkedSession.MaxPilots)
                    {
                        throw new ArgumentException($"A session can have timing for at most {LinkedSession.MaxPilots} pilots.");
                    }
                    pilot = repository.CreateNew(() => new LinkedPilotTiming(link.LinkId, pilotId));
                }
                pilots[pilotId] = pilot;
            }
            return pilot;
        }

        long nextSequence;
        if (snapshot != null)
        {
            if (session.SyncEpoch == batch.Epoch && session.NextSequence >= events.Count)
            {
                // Already applied: its response was lost.
                return;
            }
            session.ReplaceWith(snapshot);
            foreach ((Guid pilotId, LinkedPilotTimingSnapshot pilotTiming) in snapshot.PilotTiming)
            {
                (await GetPilot(pilotId).ConfigureAwait(false)).ReplaceWith(pilotTiming);
            }
            foreach (Guid pilotId in timing.GetTimedPilots(link.LinkId).Where(x => !snapshot.PilotTiming.ContainsKey(x)))
            {
                (await GetPilot(pilotId).ConfigureAwait(false)).Clear();
            }
            nextSequence = events.Count;
        }
        else
        {
            if (session.SyncEpoch != batch.Epoch)
            {
                throw new LinkOutOfStepException("NaeTime Online doesn't have the snapshot these changes follow on from.");
            }
            nextSequence = batch.FirstSequence + events.Count;
            if (nextSequence <= session.NextSequence)
            {
                // Already applied: its response was lost.
                return;
            }
            if (batch.FirstSequence > session.NextSequence)
            {
                throw new LinkOutOfStepException($"Changes {session.NextSequence} to {batch.FirstSequence - 1} haven't arrived.");
            }
            // Part of it may have been applied already, if it was sent again with more on the end.
            foreach (object @event in events.Skip((int)(session.NextSequence - batch.FirstSequence)))
            {
                await ApplyChange(session, @event, GetPilot).ConfigureAwait(false);
            }
        }

        session.RecordSync(DateTime.UtcNow);
        session.RecordSyncPosition(batch.Epoch, nextSequence);

        // The pilots before the session, which records how far through the device's events this is: if saving stops part way, the batch
        // isn't counted as applied, so the device sends it again, and what was saved of it changes nothing the second time.
        foreach (LinkedPilotTiming pilot in pilots.Values)
        {
            await repository.Save<LinkedPilotTiming, Guid>(pilot).ConfigureAwait(false);
        }
        await repository.Save<LinkedSession, Guid>(session).ConfigureAwait(false);
    }

    private static async Task ApplyChange(LinkedSession session, object @event, Func<Guid, Task<LinkedPilotTiming>> getPilot)
    {
        switch (@event)
        {
            case SessionDetailsChanged x:
                session.ChangeDetails(x.Name, x.TrackId, x.MinimumLapTime, x.MaximumLapTime);
                break;
            case SessionActivated:
                session.Activate();
                break;
            case SessionDeactivated:
                session.Deactivate();
                break;
            case SessionLaneChanged x:
                session.ChangeLane(new LinkedLane(x.Lane, x.PilotId, x.IsEnabled, x.BandId, x.FrequencyInMHz));
                break;
            case SessionPilotAttended x:
                session.PilotAttended(x.PilotId);
                break;
            case SessionPilotLeft x:
                session.PilotLeft(x.PilotId);
                break;
            case PilotDetailsChanged x:
                session.ChangePilotDetails(LinkedSessionSnapshot.LinkedPilotFrom(x));
                break;
            case RaceChanged x:
                session.ChangeRace(x.Race);
                break;
            case TrackDetailsChanged x:
                session.ChangeTrackDetails(x.TrackId, x.Name);
                break;
            case PilotDetectionRecorded x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RecordDetection(x.Detection);
                break;
            case PilotDetectionChanged x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RecordDetection(x.Detection);
                break;
            case PilotDetectionRemoved x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RemoveDetection(x.DetectionId);
                break;
            case PilotLapRecorded x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RecordLap(LinkedSessionSnapshot.ToLap(x.Lap));
                break;
            case PilotLapChanged x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RecordLap(LinkedSessionSnapshot.ToLap(x.Lap));
                break;
            case PilotLapRemoved x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).RemoveLap(x.StartDetectionId, x.EndDetectionId);
                break;
            case PilotTimingMomentsChanged x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).ChangeMoments(x.From, x.Moments);
                break;
            case PilotsMostRecentDetectionChanged x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).ChangeLastLapGateDetection(x.DetectionId);
                break;
            case PilotsMostRecentDetectionCleared x:
                (await getPilot(x.PilotId).ConfigureAwait(false)).ChangeLastLapGateDetection(null);
                break;
        }
    }
}
