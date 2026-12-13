using NaeTime.Online.Abstractions.Api;
using System.Text.Json;

namespace NaeTime.Online.Client.Sync;

/// <summary>
/// A link's integration events waiting to go to NaeTime Online, numbered as <see cref="SyncedEventBatch"/> describes: a snapshot of the
/// session that starts an epoch, then each change after it.
/// <para>
/// Kept in memory only. Starting the link again sends everything, so it's started whenever this can't be sure it has every change:
/// when the device starts up (events may have been published before it was listening), when an event couldn't be queued, when too many
/// are waiting, or when NaeTime Online says it's out of step.
/// </para>
/// </summary>
internal sealed class OnlineSyncOutbox(Guid linkId)
{
    // Past this, a snapshot is smaller than what's waiting.
    private const int MaxChanges = 50_000;

    private enum Stage
    {
        NeedsStart,
        // The snapshot is being taken: changes are held to go after it, as it may not have them.
        Starting,
        Started,
    }

    private readonly Lock _lock = new();
    private Stage _stage = Stage.NeedsStart;
    private bool _startAbandoned;
    private readonly List<SyncedEvent> _held = [];
    private Guid _epoch;
    private IReadOnlyList<SyncedEvent>? _snapshot;
    private readonly List<SyncedEvent> _changes = [];
    private long _firstChangeSequence;
    private readonly HashSet<Guid> _pilotsNeedingDetails = [];
    private readonly HashSet<Guid> _tracksNeedingDetails = [];

    public Guid LinkId { get; } = linkId;

    /// <summary>The link needs starting again from what the device has now. Until it is, nothing is sent.</summary>
    public bool NeedsStart
    {
        get
        {
            lock (_lock)
            {
                return _stage == Stage.NeedsStart;
            }
        }
    }

    /// <summary>There's something to send, or the link needs starting.</summary>
    public bool HasWaiting
    {
        get
        {
            lock (_lock)
            {
                return _stage != Stage.Started || _snapshot != null || _changes.Count > 0 || _pilotsNeedingDetails.Count > 0 || _tracksNeedingDetails.Count > 0;
            }
        }
    }

    /// <summary>Adds a change to send. Ignored while the link needs starting, as starting it sends everything anyway.</summary>
    public void Add(object @event)
    {
        SyncedEvent synced = ToSynced(@event);
        lock (_lock)
        {
            switch (_stage)
            {
                case Stage.Starting:
                    _held.Add(synced);
                    break;
                case Stage.Started:
                    _changes.Add(synced);
                    if (_changes.Count > MaxChanges)
                    {
                        RequireStartLocked();
                    }
                    break;
            }
        }
    }

    /// <summary>A pilot has joined the session, so their details need sending too.</summary>
    public void NeedPilotDetails(Guid pilotId)
    {
        lock (_lock)
        {
            if (_stage != Stage.NeedsStart)
            {
                _pilotsNeedingDetails.Add(pilotId);
            }
        }
    }

    /// <summary>The pilots whose details need adding, who are then taken as added.</summary>
    public IReadOnlyList<Guid> TakePilotsNeedingDetails()
    {
        lock (_lock)
        {
            if (_stage != Stage.Started)
            {
                return [];
            }
            List<Guid> pilots = [.. _pilotsNeedingDetails];
            _pilotsNeedingDetails.Clear();
            return pilots;
        }
    }

    /// <summary>The session is on a track, maybe a new one, so the track's details need sending too.</summary>
    public void NeedTrackDetails(Guid trackId)
    {
        lock (_lock)
        {
            if (_stage != Stage.NeedsStart)
            {
                _tracksNeedingDetails.Add(trackId);
            }
        }
    }

    /// <summary>The tracks whose details need adding, which are then taken as added.</summary>
    public IReadOnlyList<Guid> TakeTracksNeedingDetails()
    {
        lock (_lock)
        {
            if (_stage != Stage.Started)
            {
                return [];
            }
            List<Guid> tracks = [.. _tracksNeedingDetails];
            _tracksNeedingDetails.Clear();
            return tracks;
        }
    }

    /// <summary>
    /// The snapshot is about to be taken. Changes from now on are held to go after it: it may already have some of them, but changes
    /// only say how things are now, so applying one again changes nothing.
    /// </summary>
    public void BeginStart()
    {
        lock (_lock)
        {
            _stage = Stage.Starting;
            _startAbandoned = false;
            _held.Clear();
            _snapshot = null;
            _changes.Clear();
            _pilotsNeedingDetails.Clear();
            _tracksNeedingDetails.Clear();
        }
    }

    /// <summary>Starts a new epoch with the snapshot, followed by the changes held while it was taken.</summary>
    /// <returns>False when the link was told to start again while the snapshot was being taken, so it still needs starting.</returns>
    public bool CompleteStart(IEnumerable<object> snapshot)
    {
        List<SyncedEvent> events = snapshot.Select(ToSynced).ToList();
        lock (_lock)
        {
            if (_stage != Stage.Starting || _startAbandoned)
            {
                ResetLocked();
                return false;
            }
            _epoch = Guid.NewGuid();
            _snapshot = events;
            _firstChangeSequence = events.Count;
            _changes.Clear();
            _changes.AddRange(_held);
            _held.Clear();
            _stage = Stage.Started;
            return true;
        }
    }

    /// <summary>The link needs starting again: what's waiting is dropped, as starting it sends everything.</summary>
    public void RequireStart()
    {
        lock (_lock)
        {
            RequireStartLocked();
        }
    }

    /// <summary>The snapshot couldn't be taken, so the link still needs starting.</summary>
    public void AbandonStart()
    {
        lock (_lock)
        {
            if (_stage == Stage.Starting)
            {
                ResetLocked();
            }
        }
    }

    private void RequireStartLocked()
    {
        if (_stage == Stage.Starting)
        {
            // The snapshot being taken may be missing whatever this was for, so it's not used.
            _startAbandoned = true;
            return;
        }
        ResetLocked();
    }

    private void ResetLocked()
    {
        _stage = Stage.NeedsStart;
        _startAbandoned = false;
        _held.Clear();
        _snapshot = null;
        _changes.Clear();
        _pilotsNeedingDetails.Clear();
        _tracksNeedingDetails.Clear();
    }

    /// <summary>The next batch to send: the snapshot, whole, then up to <paramref name="max"/> changes at a time. Null when there's none.</summary>
    public SyncedEventBatch? Peek(int max)
    {
        lock (_lock)
        {
            if (_stage != Stage.Started)
            {
                return null;
            }
            if (_snapshot != null)
            {
                return new SyncedEventBatch(_epoch, 0, true, _snapshot);
            }
            return _changes.Count == 0 ? null : new SyncedEventBatch(_epoch, _firstChangeSequence, false, _changes.Take(max).ToList());
        }
    }

    /// <summary>NaeTime Online has the batch.</summary>
    public void Sent(SyncedEventBatch batch)
    {
        lock (_lock)
        {
            if (_stage != Stage.Started || batch.Epoch != _epoch)
            {
                // Started again since it was taken.
                return;
            }
            if (batch.IsSnapshot)
            {
                _snapshot = null;
                return;
            }
            long sent = Math.Min(batch.FirstSequence + batch.Events.Count - _firstChangeSequence, _changes.Count);
            if (sent > 0)
            {
                _changes.RemoveRange(0, (int)sent);
                _firstChangeSequence += sent;
            }
        }
    }

    private static SyncedEvent ToSynced(object @event)
        => new(SyncedEventTypes.GetName(@event.GetType()), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonSerializerOptions.Web));
}
