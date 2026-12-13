using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;
using System.Collections.Concurrent;

namespace NaeTime.Online.Client.Pilots;

/// <summary>
/// Matches pilots here to NaeTime Online pilots by email address, recording the online pilot's id on the pilot. Only the id is synced
/// from then on; the email address never is. Run before a session's pilots are synced, so their results go to the pilot's account.
/// </summary>
public sealed class OnlinePilotLinker(IServiceScopeFactory scopeFactory, OnlineApiClient api, ILogger<OnlinePilotLinker> logger)
{
    // An address with no pilot online isn't asked about again for a while: pilots are synced on every lane change.
    private static readonly TimeSpan NotFoundRetry = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, DateTime> _notFoundUntil = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Matches those of the pilots who have an email address but aren't matched yet. Failing to reach NaeTime Online is logged rather
    /// than thrown: the pilots are synced without an id, and matched next time.
    /// </summary>
    public async Task Link(IReadOnlyCollection<Guid> pilotIds, CancellationToken cancellationToken = default)
    {
        if (pilotIds.Count == 0)
        {
            return;
        }
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            IPilotQueryHandler pilotQueries = scope.ServiceProvider.GetRequiredService<IPilotQueryHandler>();
            IPilotCommandHandler pilotCommands = scope.ServiceProvider.GetRequiredService<IPilotCommandHandler>();

            List<Pilot> pilots = (await pilotQueries.GetAllPilots().ConfigureAwait(false)).ToList();
            DateTime now = DateTime.UtcNow;
            List<Pilot> unmatched = pilots
                .Where(x => pilotIds.Contains(x.Id) && x.Email != null && x.OnlinePilotId == null)
                .Where(x => !_notFoundUntil.TryGetValue(x.Email!, out DateTime until) || until <= now)
                .Take(ResolvePilotsRequest.MaxEmails)
                .ToList();
            if (unmatched.Count == 0)
            {
                return;
            }

            List<OnlinePilotMatch> matches = await api.ResolvePilots(unmatched.Select(x => x.Email!).ToList(), cancellationToken).ConfigureAwait(false);
            foreach (Pilot pilot in unmatched)
            {
                if (matches.FirstOrDefault(x => x.Email == pilot.Email) is not OnlinePilotMatch match)
                {
                    _notFoundUntil[pilot.Email!] = now + NotFoundRetry;
                    continue;
                }
                _notFoundUntil.TryRemove(pilot.Email!, out _);
                // Another pilot here may already be matched to them, such as one created from their sign up before this one had their email.
                if (pilots.Any(x => x.Id != pilot.Id && x.OnlinePilotId == match.PilotId))
                {
                    logger.LogInformation("Pilot {PilotId} has the email of a NaeTime Online pilot another pilot here is already matched to", pilot.Id);
                    continue;
                }
                await pilotCommands.LinkOnlinePilot(pilot.Id, match.PilotId).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Couldn't match pilots to NaeTime Online pilots");
        }
        finally
        {
            _gate.Release();
        }
    }
}
