using NaeTime.Online.Abstractions.Api;
using System.Text;
using System.Text.Json;

namespace NaeTime.Online.Client.Sync;

/// <summary>
/// A link's integration events waiting to go to NaeTime Online, kept on disk so they're sent once the device is back online, even after
/// a restart. Events are appended as they're published and removed once NaeTime Online has them.
/// </summary>
internal sealed class OnlineSyncOutbox
{
    private readonly string _eventsPath;
    private readonly string _resetPath;
    private readonly Lock _lock = new();
    private readonly List<SyncedEvent> _events = [];

    private OnlineSyncOutbox(string directory, Guid linkId)
    {
        LinkId = linkId;
        _eventsPath = Path.Combine(directory, $"{linkId}.jsonl");
        _resetPath = Path.Combine(directory, $"{linkId}.reset");
    }

    public Guid LinkId { get; }

    /// <summary>
    /// The link needs starting again from what the device has now: it's new, its events were lost, or NaeTime Online said it's out of
    /// step. Until it is, nothing is sent.
    /// </summary>
    public bool NeedsStart { get; private set; }

    /// <summary>The events waiting start the link again, so NaeTime Online forgets what it had first.</summary>
    public bool IsStart { get; private set; }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _events.Count;
            }
        }
    }

    /// <summary>Opens the link's outbox. A link without one hasn't been started, or lost its events, so it needs starting.</summary>
    public static OnlineSyncOutbox Open(string directory, Guid linkId)
    {
        Directory.CreateDirectory(directory);
        OnlineSyncOutbox outbox = new(directory, linkId);
        if (!File.Exists(outbox._eventsPath))
        {
            outbox.NeedsStart = true;
            return outbox;
        }
        try
        {
            foreach (string line in File.ReadLines(outbox._eventsPath))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    outbox._events.Add(JsonSerializer.Deserialize<SyncedEvent>(line, JsonSerializerOptions.Web)!);
                }
            }
            outbox.IsStart = File.Exists(outbox._resetPath);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A torn write from a power cut: start the link again rather than send part of an event.
            outbox._events.Clear();
            outbox.NeedsStart = true;
        }
        return outbox;
    }

    /// <summary>Adds an event to send. Ignored while the link needs starting, as starting it sends everything anyway.</summary>
    public void Add(object @event)
    {
        lock (_lock)
        {
            if (NeedsStart)
            {
                return;
            }
            SyncedEvent synced = ToSynced(@event);
            _events.Add(synced);
            File.AppendAllText(_eventsPath, JsonSerializer.Serialize(synced, JsonSerializerOptions.Web) + "\n", Encoding.UTF8);
        }
    }

    /// <summary>Replaces whatever was waiting with the events that start the link again.</summary>
    public void Start(IEnumerable<object> events)
    {
        lock (_lock)
        {
            _events.Clear();
            _events.AddRange(events.Select(ToSynced));
            File.WriteAllText(_resetPath, string.Empty);
            Rewrite();
            IsStart = true;
            NeedsStart = false;
        }
    }

    /// <summary>The link needs starting again: what's waiting is dropped, as starting it sends everything.</summary>
    public void RequireStart()
    {
        lock (_lock)
        {
            _events.Clear();
            NeedsStart = true;
            IsStart = false;
            TryDelete(_eventsPath);
            TryDelete(_resetPath);
        }
    }

    /// <summary>The next events to send, and whether they start the link.</summary>
    public (IReadOnlyList<SyncedEvent> Events, bool IsStart) Peek(int max)
    {
        lock (_lock)
        {
            return (_events.Take(max).ToList(), IsStart);
        }
    }

    /// <summary>NaeTime Online has the first <paramref name="count"/> events.</summary>
    public void Sent(int count)
    {
        lock (_lock)
        {
            _events.RemoveRange(0, Math.Min(count, _events.Count));
            if (IsStart)
            {
                IsStart = false;
                TryDelete(_resetPath);
            }
            Rewrite();
        }
    }

    public void Delete()
    {
        lock (_lock)
        {
            _events.Clear();
            TryDelete(_eventsPath);
            TryDelete(_resetPath);
        }
    }

    private void Rewrite()
    {
        string temporary = _eventsPath + ".tmp";
        File.WriteAllLines(temporary, _events.Select(x => JsonSerializer.Serialize(x, JsonSerializerOptions.Web)), Encoding.UTF8);
        File.Move(temporary, _eventsPath, overwrite: true);
    }

    private static SyncedEvent ToSynced(object @event)
        => new(SyncedEventTypes.GetName(@event.GetType()), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonSerializerOptions.Web));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
