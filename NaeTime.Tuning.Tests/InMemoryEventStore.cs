using EventDbLite.Abstractions;
using EventDbLite.Aggregates;
using EventDbLite.Exceptions;
using EventDbLite.Handlers;
using EventDbLite.Handlers.Abstractions;
using EventDbLite.Projections;
using EventDbLite.Serialization;
using EventDbLite.Streams;
using Microsoft.Extensions.Logging.Abstractions;

namespace NaeTime.Tuning.Tests;

/// <summary>
/// Keeps events in memory, so aggregates can be saved and loaded through the real repository. Saves are checked against the
/// stream's version like the real store, and reads yield first so callers running at the same time interleave.
/// </summary>
internal sealed class InMemoryEventStore : IEventStoreLite
{
    private readonly Lock _lock = new();
    private readonly List<StreamEvent> _events = [];
    private int _conflicts;

    public IReadOnlyList<StreamEvent> Events
    {
        get
        {
            lock (_lock)
            {
                return _events.ToList();
            }
        }
    }

    /// <summary>The saves refused because the stream had moved on since the aggregate was loaded.</summary>
    public int Conflicts => _conflicts;

    public IAsyncEnumerable<StreamEvent> ReadStreamEvents(string streamName, StreamDirection direction, StreamPosition fromPosition)
        => Yield(() => _events.Where(x => x.StreamName == streamName).ToList());

    public IAsyncEnumerable<StreamEvent> ReadAllEvents(StreamDirection direction, Position fromPosition)
        => Yield(() => _events.ToList());

    public Task AppendToStreamAsync(string streamName, IEnumerable<EventData> data, StreamState expectedState)
    {
        lock (_lock)
        {
            long streamVersion = _events.Count(x => x.StreamName == streamName);
            bool expected = (long)expectedState == (long)StreamState.Any
                || ((long)expectedState == (long)StreamState.NoStream ? streamVersion == 0 : (long)expectedState == streamVersion);
            if (!expected)
            {
                Interlocked.Increment(ref _conflicts);
                throw new ConcurrencyException(expectedState, new StreamPosition((ulong)streamVersion));
            }

            foreach (EventData eventData in data)
            {
                ulong streamOrdinal = (ulong)_events.Count(x => x.StreamName == streamName) + 1;
                _events.Add(new StreamEvent(Guid.NewGuid(), streamName, streamOrdinal, Position.At((ulong)_events.Count + 1), eventData));
            }
        }
        return Task.CompletedTask;
    }

    public IStreamSubscription SubscribeToStream(string streamName, StreamPosition from) => throw new NotSupportedException();
    public IStreamSubscription SubscribeToAllStreams(Position from) => throw new NotSupportedException();

    private async IAsyncEnumerable<StreamEvent> Yield(Func<List<StreamEvent>> read)
    {
        await Task.Yield();

        List<StreamEvent> events;
        lock (_lock)
        {
            events = read();
        }

        foreach (StreamEvent streamEvent in events)
        {
            yield return streamEvent;
        }
    }
}

/// <summary>A repository and event store, with a way to play the stored events into a projection the way EventDbLite does.</summary>
internal sealed class EventStoreFixture
{
    private readonly JsonEventSerializer _serializer = new();
    private readonly HandlerProvider _handlerProvider;

    public EventStoreFixture()
    {
        _handlerProvider = new HandlerProvider(_serializer);
        Repository = new AggregateRepository(Store, _serializer, _handlerProvider);
    }

    public InMemoryEventStore Store { get; } = new();
    public IAggregateRepository Repository { get; }

    /// <summary>A projection provider reading the stored events, creating projections from <paramref name="services"/>.</summary>
    public ProjectionProvider ProjectionProvider(IServiceProvider services)
        => new(services, Store, _serializer, new InMemorySnapshopRepository(), _handlerProvider, NullLogger<ProjectionProvider>.Instance);

    /// <summary>The stored events of type <typeparamref name="T"/>, in order.</summary>
    public IReadOnlyList<T> Events<T>()
    {
        string identifier = _serializer.GetIdentifier(typeof(T));
        return Store.Events.Where(x => x.Data.Identifier == identifier).Select(x => (T)_serializer.DeserializeEvent(x.Data.Payload, typeof(T))!).ToList();
    }

    /// <summary>The names of the events stored, in order.</summary>
    public IReadOnlyList<string> EventNames => Store.Events.Select(x => x.Data.Identifier).ToList();

    public T Project<T>(T projection) where T : notnull
    {
        foreach (StreamEvent streamEvent in Store.Events)
        {
            Handler? handler = _handlerProvider.GetHandlerMethod(projection.GetType(), streamEvent.Data.Identifier);
            if (handler is null)
            {
                continue;
            }
            object payload = _serializer.DeserializeEvent(streamEvent.Data.Payload, handler.TargetType)!;
            handler.Action(projection, payload);
        }
        return projection;
    }
}
