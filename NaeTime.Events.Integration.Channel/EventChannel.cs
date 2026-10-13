using NaeTime.Events.Integration.Abstractions;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;

namespace NaeTime.Events.Integration.Channel;

public sealed class EventChannel : IEventChannel
{
    private readonly Channel<EventEnvelope> _channel;

    public EventChannel(Channel<EventEnvelope> channel)
    {
        _channel = channel;
    }

    public ValueTask PublishAsync(Type eventType, object @event, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return _channel.Writer.WriteAsync(new EventEnvelope(eventType, @event, DateTimeOffset.UtcNow), cancellationToken);
    }

    public bool TryPublish(Type eventType, object @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return _channel.Writer.TryWrite(new EventEnvelope(eventType, @event, DateTimeOffset.UtcNow));
    }

    public async IAsyncEnumerable<object> SubscribeAsync(Type eventType, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (EventEnvelope envelope in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            if (eventType.IsInstanceOfType(envelope.Event))
            {
                yield return envelope.Event;
            }
        }
    }
}
