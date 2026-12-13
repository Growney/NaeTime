using NaeTime.Events.Domain;
using NaeTime.Online.Abstractions;
using System.Collections.Concurrent;

namespace NaeTime.Online.Client.Links;

/// <summary>The sessions on this device that are timing club sessions in NaeTime Online.</summary>
public class OnlineSessionLinkProjection
{
    private readonly ConcurrentDictionary<Guid, OnlineSessionLink> _links = new();
    // (session, online pilot) for each signed up pilot brought into a session here.
    private readonly ConcurrentDictionary<(Guid SessionId, Guid OnlinePilotId), bool> _importedPilots = new();

    /// <summary>The pilot who signed up online has already been brought into the session here.</summary>
    public bool HasImported(Guid sessionId, Guid onlinePilotId) => _importedPilots.ContainsKey((sessionId, onlinePilotId));

    private void When(OnlineSessionPilotsImported imported)
    {
        foreach (Guid pilotId in imported.OnlinePilotIds)
        {
            _importedPilots[(imported.SessionId, pilotId)] = true;
        }
    }

    /// <summary>Raised when a session is linked or unlinked.</summary>
    public event Action<Guid>? Changed;

    public IReadOnlyList<OnlineSessionLink> GetLinks() => _links.Values.OrderBy(x => x.LinkedUtc).ToList();
    public OnlineSessionLink? GetLink(Guid sessionId) => _links.TryGetValue(sessionId, out OnlineSessionLink? link) ? link : null;
    /// <summary>The session on this device timing the club session, if one is.</summary>
    public OnlineSessionLink? GetLinkToOnlineSession(Guid onlineSessionId) => _links.Values.FirstOrDefault(x => x.OnlineSessionId == onlineSessionId);

    /// <summary>Waits briefly for a change that was just saved to reach the projection.</summary>
    public async Task WaitFor(Guid sessionId, Func<OnlineSessionLink?, bool> condition, CancellationToken cancellationToken = default)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(3);
        while (!condition(GetLink(sessionId)) && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }
    }

    private void When(OnlineSessionLinked linked)
    {
        _links[linked.SessionId] = new OnlineSessionLink(linked.SessionId, linked.OnlineSessionId, linked.LinkId, linked.OnlineSessionName, linked.ClubName, linked.ServerUrl, linked.ResultsUrl, linked.LinkedUtc, linked.ClubId);
        Changed?.Invoke(linked.SessionId);
    }

    private void When(OnlineSessionUnlinked unlinked)
    {
        _links.TryRemove(unlinked.SessionId, out _);
        Changed?.Invoke(unlinked.SessionId);
    }
}
