namespace NaeTime.Announcer.Models;

/// <param name="ExpiresUtc">When set, the announcement is dropped if it can't be started by then; for callouts that are wrong once late, such as a countdown.</param>
/// <param name="GetMessageWhenSpoken">
/// When set, the message is worked out just before it's spoken (replacing <paramref name="Message"/>), for callouts that depend on
/// when they're heard, such as the time left to a race start. Returning null skips the announcement.
/// </param>
public record class Announcement(string Message, IDictionary<string, object> Data, DateTime? ExpiresUtc = null, Func<string?>? GetMessageWhenSpoken = null);
