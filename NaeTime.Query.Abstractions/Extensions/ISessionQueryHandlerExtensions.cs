using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Query.Abstractions;
public static class ISessionQueryHandlerExtensions
{
    /// <returns>The timers used by the active session, which are the timers on its track. Empty when no session is active.</returns>
    public static async Task<IReadOnlySet<Guid>> GetActiveSessionTimerIds(this ISessionQueryHandler sessionQueryHandler, ITrackQueryHandler trackQueryHandler)
    {
        Session? session = await sessionQueryHandler.GetActiveSession();
        if (session is null)
        {
            return new HashSet<Guid>();
        }

        Track? track = await trackQueryHandler.GetTrack(session.TrackId);
        if (track is null)
        {
            return new HashSet<Guid>();
        }

        return track.Detectors.Select(x => x.Id).ToHashSet();
    }
}
