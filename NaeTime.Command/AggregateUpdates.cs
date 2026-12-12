using EventDbLite.Abstractions;
using EventDbLite.Aggregates;
using EventDbLite.Exceptions;

namespace NaeTime.Command;

internal static class AggregateUpdates
{
    /// <summary>Loads, changes and saves an aggregate, going round again if it changed in between.</summary>
    public static Task Update<TAggregate, TKey>(this IAggregateRepository repository, TKey key, Action<TAggregate> update)
        where TAggregate : AggregateRoot<TKey>, new()
        where TKey : notnull
        => ConcurrencyException.Retry(async () =>
        {
            TAggregate aggregate = await repository.Get<TAggregate, TKey>(key).ConfigureAwait(false) ?? throw new ArgumentException("Aggregate not found", nameof(key));
            update(aggregate);
            await repository.Save<TAggregate, TKey>(aggregate).ConfigureAwait(false);
        });
}
