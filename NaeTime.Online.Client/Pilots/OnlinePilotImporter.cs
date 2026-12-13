using EventDbLite.Abstractions;
using EventDbLite.Exceptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Command.Abstractions;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Abstractions.Api;
using NaeTime.Online.Client.Authentication;
using NaeTime.Online.Client.Links;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Online.Client.Pilots;

/// <summary>
/// Brings the pilots who signed up for an online session into the session timing it here. Each is matched to a pilot here by their
/// online id, or else by email address (recording the id), or created with the details they gave online when there's none, then added
/// to the session. Each sign up is only brought in
/// once, so a pilot the marshal takes out of the session stays out; pilots who withdraw online stay in, as they may still turn up.
/// </summary>
public sealed class OnlinePilotImporter(IServiceScopeFactory scopeFactory, OnlineApiClient api, OnlineSessionLinkProjection links, ILogger<OnlinePilotImporter> logger)
{
    // One import at a time, so two can't both create a pilot for the same email address.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <exception cref="InvalidOperationException">The session isn't timing an online session.</exception>
    public async Task<OnlinePilotImport> Import(Guid sessionId, CancellationToken cancellationToken = default)
    {
        OnlineSessionLink link = links.GetLink(sessionId) ?? throw new InvalidOperationException("This session isn't published to NaeTime Online.");
        IReadOnlyList<OnlineSessionPilot> signedUp = await api.GetSessionPilots(link.OnlineSessionId, cancellationToken).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            IServiceProvider services = scope.ServiceProvider;
            ITimingQueryHandler timing = services.GetRequiredService<ITimingQueryHandler>();
            IPilotQueryHandler pilotQueries = services.GetRequiredService<IPilotQueryHandler>();
            IPilotCommandHandler pilotCommands = services.GetRequiredService<IPilotCommandHandler>();
            IOpenPracticeCommandHandler openPractice = services.GetRequiredService<IOpenPracticeCommandHandler>();

            // A session that was just started online may not have reached the timing projection yet.
            OpenPracticeSession? session = await timing.GetByIdAsync(sessionId).ConfigureAwait(false);
            for (DateTime giveUp = DateTime.UtcNow.AddSeconds(3); session == null && DateTime.UtcNow < giveUp; session = await timing.GetByIdAsync(sessionId).ConfigureAwait(false))
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
            if (session == null)
            {
                throw new InvalidOperationException("The session no longer exists on this device.");
            }
            List<Pilot> pilots = (await pilotQueries.GetAllPilots().ConfigureAwait(false)).ToList();

            int created = 0;
            int added = 0;
            List<Guid> imported = [];
            foreach (OnlineSessionPilot online in signedUp.Where(x => !links.HasImported(sessionId, x.PilotId)))
            {
                if (PilotEmail.TryNormalise(online.Email) is not string email)
                {
                    continue;
                }
                Guid pilotId;
                // What the marshal has here is kept for a pilot already here: they may know the pilot better than their account does.
                if (pilots.FirstOrDefault(x => x.OnlinePilotId == online.PilotId) is Pilot matched)
                {
                    pilotId = matched.Id;
                }
                else if (pilots.FirstOrDefault(x => x.Email == email) is Pilot existing)
                {
                    pilotId = existing.Id;
                    if (existing.OnlinePilotId == null)
                    {
                        await TryLink(pilotCommands, pilotId, online.PilotId).ConfigureAwait(false);
                    }
                }
                else
                {
                    pilotId = Guid.NewGuid();
                    await pilotCommands.CreatePilot(pilotId, online.Firstname, online.Lastname, online.Callsign, null, online.Colour, email).ConfigureAwait(false);
                    await TryLink(pilotCommands, pilotId, online.PilotId).ConfigureAwait(false);
                    pilots.Add(new Pilot(pilotId, online.Firstname, online.Lastname, online.Callsign, false, online.Colour, email, online.PilotId));
                    created++;
                }
                if (!session.AttendingPilots.Contains(pilotId))
                {
                    await openPractice.AddPilot(sessionId, pilotId).ConfigureAwait(false);
                    added++;
                }
                imported.Add(online.PilotId);
            }

            if (imported.Count > 0)
            {
                await RecordImported(sessionId, imported).ConfigureAwait(false);
                logger.LogInformation("Brought {Count} pilots who signed up in NaeTime Online into session {SessionId}: {Created} created, {Added} added", imported.Count, sessionId, created, added);
            }
            return new OnlinePilotImport(signedUp.Count, created, added);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Matches the pilot to the online pilot, unless another pilot here just was (they're still added to the session).</summary>
    private async Task TryLink(IPilotCommandHandler pilotCommands, Guid pilotId, Guid onlinePilotId)
    {
        try
        {
            await pilotCommands.LinkOnlinePilot(pilotId, onlinePilotId).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogInformation("Pilot {PilotId} wasn't matched to NaeTime Online pilot {OnlinePilotId}: {Reason}", pilotId, onlinePilotId, ex.Message);
        }
    }

    private async Task RecordImported(Guid sessionId, IReadOnlyList<Guid> onlinePilotIds)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        IAggregateRepository repository = scope.ServiceProvider.GetRequiredService<IAggregateRepository>();
        await ConcurrencyException.Retry(async () =>
        {
            SessionOnlineLink link = await repository.Get<SessionOnlineLink, Guid>(sessionId).ConfigureAwait(false)
                ?? throw new InvalidOperationException("This session isn't published to NaeTime Online.");
            link.RecordPilotsImported(onlinePilotIds);
            await repository.Save<SessionOnlineLink, Guid>(link).ConfigureAwait(false);
        }).ConfigureAwait(false);
        DateTime giveUp = DateTime.UtcNow.AddSeconds(3);
        while (onlinePilotIds.Any(x => !links.HasImported(sessionId, x)) && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Now and then brings pilots who've signed up since into the active session, when it's timing a session for NaeTime Online, so late
/// sign ups reach the marshal without anyone asking for them. Other sessions get theirs when they're started, or when asked.
/// </summary>
public sealed class OnlinePilotImportService(IServiceScopeFactory scopeFactory, OnlinePilotImporter importer, OnlineSessionLinkProjection links,
    OnlineAuthenticationService authentication, ILogger<OnlinePilotImportService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (!authentication.IsConnected)
                {
                    continue;
                }
                foreach (OnlineSessionLink link in links.GetLinks())
                {
                    try
                    {
                        using (IServiceScope scope = scopeFactory.CreateScope())
                        {
                            ITimingQueryHandler timing = scope.ServiceProvider.GetRequiredService<ITimingQueryHandler>();
                            if (await timing.GetByIdAsync(link.SessionId).ConfigureAwait(false) is not { IsActive: true })
                            {
                                continue;
                            }
                        }
                        await importer.Import(link.SessionId, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogDebug(ex, "Couldn't bring pilots who signed up in NaeTime Online into session {SessionId}", link.SessionId);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
