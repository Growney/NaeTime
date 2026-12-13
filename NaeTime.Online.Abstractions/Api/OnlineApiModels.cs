using System.Text.Json;

namespace NaeTime.Online.Abstractions.Api;

/// <summary>The signed in NaeTime Online user.</summary>
public record OnlineUser(string Id, string UserName);

/// <summary>A club session the signed in user organises, that a NaeTime client session can be linked to.</summary>
/// <param name="LinkedClientSessionId">The client session currently linked to it, if any.</param>
public record OnlineLinkableSession(Guid Id, Guid ClubId, string ClubName, string Name, DateTime StartsUtc, string? Location, Guid? LinkedClientSessionId, string? LinkedClientSessionName, string? LinkedDeviceName);

public record LinkSessionRequest(Guid ClientSessionId, string ClientSessionName, string? DeviceName);

/// <param name="LinkId">Identifies the link. Timing is uploaded against it.</param>
/// <param name="ResultsUrl">Absolute URL of the session's public results.</param>
public record LinkSessionResponse(Guid OnlineSessionId, Guid LinkId, string OnlineSessionName, string ClubName, string ResultsUrl);

/// <summary>The state of a link's sync, which also tells the device the link still exists.</summary>
/// <param name="LastSyncUtc">When NaeTime Online last received timing for the link; null until it has.</param>
public record LinkSyncState(Guid LinkId, DateTime? LastSyncUtc);

/// <summary>One of the device's integration events about a linked session, in the order the device recorded it.</summary>
/// <param name="Type">The event's type name: one of <see cref="SyncedEventTypes"/>.</param>
/// <param name="Data">The event, serialised with the web defaults.</param>
public record SyncedEvent(string Type, JsonElement Data);

/// <summary>
/// A batch of a linked session's integration events, applied in order. Uploading the same batch again changes nothing, so a batch
/// whose response was lost can be sent again.
/// </summary>
/// <param name="Reset">
/// Forget everything synced for the link before applying the events. Sent when the device starts the link again from what it has now,
/// such as when it's just been linked or NaeTime Online said it was out of step.
/// </param>
public record SyncedEventBatch(bool Reset, IReadOnlyList<SyncedEvent> Events);

public static class OnlineApiRoutes
{
    public const string Me = "api/me";
    public const string LinkableSessions = "api/sessions/linkable";
    public static string Link(Guid onlineSessionId) => $"api/sessions/{onlineSessionId}/link";
    public static string SyncState(Guid linkId) => $"api/links/{linkId}/sync";
    public static string Events(Guid linkId) => $"api/links/{linkId}/events";
}
