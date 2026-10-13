using System;
using System.Collections.Generic;
using System.Text;

namespace NaeTime.Events.Integration.Abstractions;

public interface IEventChannel
{
    ValueTask PublishAsync(Type eventType, object @event, CancellationToken cancellationToken = default);
    bool TryPublish(Type eventType, object @event);
    IAsyncEnumerable<object> SubscribeAsync(Type eventType, CancellationToken cancellationToken = default);
}