using EventDbLite.Abstractions;
using EventDbLite.Aggregates;
using EventDbLite.Handlers;
using EventDbLite.Handlers.Abstractions;
using EventDbLite.Serialization;
using EventDbLite.Streams;

namespace NaeTime.Tuning.Tests;

/// <summary>Keeps events in memory, so aggregates can be saved and loaded through the real repository.</summary>
internal sealed class InMemoryEventStore : IEventStoreLite
{
    private readonly List<StreamEvent> _events = [];

    public IReadOnlyList<StreamEvent> Events => _events;

    public IAsyncEnumerable<StreamEvent> ReadStreamEvents(string streamName, StreamDirection direction, StreamPosition fromPosition)
        => Yield(_events.Where(x => x.StreamName == streamName).ToList());

    public IAsyncEnumerable<StreamEvent> ReadAllEvents(StreamDirection direction, Position fromPosition)
        => Yield(_events.ToList());

    public Task AppendToStreamAsync(string streamName, IEnumerable<EventData> data, StreamState expectedState)
    {
        foreach (EventData eventData in data)
        {
            ulong streamOrdinal = (ulong)_events.Count(x => x.StreamName == streamName) + 1;
            _events.Add(new StreamEvent(Guid.NewGuid(), streamName, streamOrdinal, Position.At((ulong)_events.Count + 1), eventData));
        }
        return Task.CompletedTask;
    }

    public IStreamSubscription SubscribeToStream(string streamName, StreamPosition from) => throw new NotSupportedException();
    public IStreamSubscription SubscribeToAllStreams(Position from) => throw new NotSupportedException();

    private static async IAsyncEnumerable<StreamEvent> Yield(List<StreamEvent> events)
    {
        foreach (StreamEvent streamEvent in events)
        {
            yield return streamEvent;
        }
        await Task.CompletedTask;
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
