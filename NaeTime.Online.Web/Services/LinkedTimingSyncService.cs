using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using NaeTime.Events.Integration;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Web.Domain;
using System.Collections.Concurrent;
using System.Text.Json;

namespace NaeTime.Online.Web.Services;

/// <summary>
/// Applies the integration events a device syncs for a link, in the order it sent them: each is handed to the link's aggregates, which
/// record what actually changed as NaeTime Online's own events.
/// </summary>
public class LinkedTimingSyncService(IAggregateRepository repository, LinkedTimingProjection timing)
{
    public const int MaxEventsPerBatch = 5000;

    // One batch at a time per link, so the device's batches are applied in the order it sent them.
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    /// <exception cref="ArgumentException">The batch isn't valid: nothing was applied.</exception>
    /// <exception cref="LinkOutOfStepException">The batch doesn't fit what's here, so the device needs to start the link again.</exception>
    public async Task Apply(SessionLinkView link, SyncedEventBatch batch)
    {
        if (batch.Events.Count > MaxEventsPerBatch)
        {
            throw new ArgumentException($"A batch can have at most {MaxEventsPerBatch} events.");
        }
        // Read every event first, so a batch with one bad event changes nothing.
        List<object> events = batch.Events.Select(Read).ToList();

        SemaphoreSlim gate = _locks.GetOrAdd(link.LinkId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // Applying a batch again changes nothing that it already changed, so a conflict just starts it again.
            await ConcurrencyException.Retry(() => ApplyBatch(link, batch.Reset, events)).ConfigureAwait(false);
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

    private async Task ApplyBatch(SessionLinkView link, bool reset, IReadOnlyList<object> events)
    {
        LinkedSession session = await repository.Get<LinkedSession, Guid>(link.LinkId).ConfigureAwait(false)
            ?? repository.CreateNew(() => new LinkedSession(link.LinkId, link.ClientSessionId));
        Dictionary<Guid, LinkedPilotTiming> pilots = [];

        async Task<LinkedPilotTiming> GetPilot(Guid sessionId, Guid pilotId)
        {
            CheckSession(link, sessionId);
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

        session.RecordSync(DateTime.UtcNow);
        if (reset)
        {
            session.Reset();
            foreach (Guid pilotId in timing.GetTimedPilots(link.LinkId))
            {
                (await GetPilot(link.ClientSessionId, pilotId).ConfigureAwait(false)).Clear();
            }
        }

        foreach (object @event in events)
        {
            switch (@event)
            {
                case SessionDetailsChanged x:
                    CheckSession(link, x.SessionId);
                    session.ChangeDetails(x.Name, x.TrackId, x.MinimumLapTime, x.MaximumLapTime);
                    break;
                case SessionActivated x:
                    CheckSession(link, x.SessionId);
                    session.Activate();
                    break;
                case SessionDeactivated x:
                    CheckSession(link, x.SessionId);
                    session.Deactivate();
                    break;
                case SessionLaneChanged x:
                    CheckSession(link, x.SessionId);
                    session.ChangeLane(new LinkedLane(x.Lane, x.PilotId, x.IsEnabled, x.BandId, x.FrequencyInMHz));
                    break;
                case SessionPilotAttended x:
                    CheckSession(link, x.SessionId);
                    session.PilotAttended(x.PilotId);
                    break;
                case PilotDetailsChanged x:
                    session.ChangePilotDetails(new LinkedPilot(x.PilotId, x.Firstname, x.Lastname, x.Callsign, x.Colour));
                    break;
                case RaceChanged x:
                    CheckSession(link, x.SessionId);
                    session.ChangeRace(x.Race);
                    break;
                case PilotDetectionRecorded x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RecordDetection(x.Detection);
                    break;
                case PilotDetectionChanged x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RecordDetection(x.Detection);
                    break;
                case PilotDetectionRemoved x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RemoveDetection(x.DetectionId);
                    break;
                case PilotLapRecorded x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RecordLap(ToLap(x.Lap));
                    break;
                case PilotLapChanged x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RecordLap(ToLap(x.Lap));
                    break;
                case PilotLapRemoved x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).RemoveLap(x.StartDetectionId, x.EndDetectionId);
                    break;
                case PilotTimingMomentsChanged x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).ChangeMoments(x.From, x.Moments);
                    break;
                case PilotsMostRecentDetectionChanged x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).ChangeLastLapGateDetection(x.DetectionId);
                    break;
                case PilotsMostRecentDetectionCleared x:
                    (await GetPilot(x.SessionId, x.PilotId).ConfigureAwait(false)).ChangeLastLapGateDetection(null);
                    break;
            }
        }

        // The session first, as it starts the link that the pilots' timing belongs to.
        await repository.Save<LinkedSession, Guid>(session).ConfigureAwait(false);
        foreach (LinkedPilotTiming pilot in pilots.Values)
        {
            await repository.Save<LinkedPilotTiming, Guid>(pilot).ConfigureAwait(false);
        }
    }

    private static void CheckSession(SessionLinkView link, Guid sessionId)
    {
        if (sessionId != link.ClientSessionId)
        {
            throw new ArgumentException("An event is about a session other than the linked one.");
        }
    }

    private static LinkedLap ToLap(TimedLap lap) => new(lap.StartDetectionId, lap.EndDetectionId, lap.Duration, lap.Splits);
}
