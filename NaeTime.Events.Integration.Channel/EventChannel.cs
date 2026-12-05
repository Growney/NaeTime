using NaeTime.Events.Integration.Abstractions;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;

namespace NaeTime.Events.Integration.Channel;

/// <summary>
/// In-process publish/subscribe channel. Every subscriber receives its own copy of each
/// published event (fan-out), so independent subscribers never compete for events.
/// Subscribers only receive events published after they subscribed.
/// </summary>
public sealed class EventChannel : IEventChannel
{
    private sealed class Subscription
    {
        public Subscription(Type? eventType)
        {
            EventType = eventType;
            Channel = System.Threading.Channels.Channel.CreateUnbounded<EventEnvelope>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
        }

        // Null means the subscriber receives every event.
        public Type? EventType { get; }
        public Channel<EventEnvelope> Channel { get; }

        public bool Accepts(EventEnvelope envelope) => EventType is null || EventType.IsInstanceOfType(envelope.Event);
    }

    private readonly ConcurrentDictionary<Subscription, byte> _subscriptions = new();

    public ValueTask PublishAsync(Type eventType, object @event, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TryPublish(eventType, @event);
        return ValueTask.CompletedTask;
    }

    public bool TryPublish(Type eventType, object @event)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(@event);

        EventEnvelope envelope = new(eventType, @event, DateTimeOffset.UtcNow);
        bool allWritten = true;
        foreach (Subscription subscription in _subscriptions.Keys)
        {
            if (subscription.Accepts(envelope))
            {
                // Unbounded channels only reject writes once completed (i.e. the subscriber has gone).
                allWritten &= subscription.Channel.Writer.TryWrite(envelope);
            }
        }
        return allWritten;
    }

    public async IAsyncEnumerable<object> SubscribeAsync(Type eventType, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        await foreach (EventEnvelope envelope in SubscribeEnvelopesAsync(eventType, cancellationToken).ConfigureAwait(false))
        {
            yield return envelope.Event;
        }
    }

    /// <summary>
    /// Subscribes to every published event, including the type it was published as.
    /// </summary>
    public IAsyncEnumerable<EventEnvelope> SubscribeEnvelopesAsync(CancellationToken cancellationToken = default)
        => SubscribeEnvelopesAsync(null, cancellationToken);

    private async IAsyncEnumerable<EventEnvelope> SubscribeEnvelopesAsync(Type? eventType, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Subscription subscription = new(eventType);
        _subscriptions.TryAdd(subscription, 0);
        try
        {
            await foreach (EventEnvelope envelope in subscription.Channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return envelope;
            }
        }
        finally
        {
            _subscriptions.TryRemove(subscription, out _);
            subscription.Channel.Writer.TryComplete();
        }
    }
}
