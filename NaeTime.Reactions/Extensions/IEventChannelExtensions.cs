using NaeTime.Reactions.Abstractions;
using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Reactions.Abstractions;

public static class IEventChannelExtensions
{
    public static Task On<T>(this IEventChannel channel, Func<T, Task> handler, CancellationToken token)
        => On(channel, handler, token);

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
