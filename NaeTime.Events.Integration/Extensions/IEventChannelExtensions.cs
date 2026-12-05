using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace NaeTime.Events.Integration.Abstractions;

public static class IEventChannelExtensions
{
    public static ValueTask PublishAsync<TEvent>(this IEventChannel channel, TEvent @event, CancellationToken cancellationToken = default)
        => channel.PublishAsync(typeof(TEvent), @event!, cancellationToken);

    public static bool TryPublish<TEvent>(this IEventChannel channel, TEvent @event)
        => channel.TryPublish(typeof(TEvent), @event!);

    public static async IAsyncEnumerable<TEvent> SubscribeAsync<TEvent>(this IEventChannel channel, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var @event in channel.SubscribeAsync(typeof(TEvent), cancellationToken))
        {
            yield return (TEvent)@event;
        }
    }

    public static Task On<T>(this IEventChannel channel, Func<T, Task> handler, CancellationToken token)
        => On(channel, handler, null, token);

    public static async Task On<T>(this IEventChannel channel, Func<T,Task> handler, Func<T, bool>? predicate, CancellationToken token)
    {
        await foreach(var item in channel.SubscribeAsync<T>(token))
        {
            if(predicate is not null)
            {
                if (!predicate(item))
                {
                    continue;
                }
            }

            await handler(item);
        }
    }
}
