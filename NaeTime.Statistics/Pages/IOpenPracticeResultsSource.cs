using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Statistics.Pages;

/// <summary>The kinds of data behind the open practice results pages.</summary>
[Flags]
public enum OpenPracticeResultsData
{
    None = 0,
    /// <summary>The session itself: its name, lanes and the pilots attending.</summary>
    Session = 1,
    /// <summary>Pilots' names and colours.</summary>
    Pilots = 2,
    /// <summary>Pilots' detections, laps and records.</summary>
    Timing = 4,
    Races = 8,
}

/// <param name="SessionId">The session whose data changed.</param>
public record OpenPracticeResultsChange(Guid SessionId, OpenPracticeResultsData Data)
{
    public bool Affects(Guid sessionId, OpenPracticeResultsData data) => SessionId == sessionId && (Data & data) != OpenPracticeResultsData.None;
}

/// <summary>
/// Where the open practice results pages get their data, so the same pages show results on the NaeTime client and on NaeTime Online.
/// The pages read the current state, then read it again when <see cref="Changed"/> says something they show changed.
/// </summary>
public interface IOpenPracticeResultsSource
{
    Task<OpenPracticeSession?> GetSession(Guid sessionId);
    /// <summary>The pilots who may appear in the session's results.</summary>
    Task<IEnumerable<Pilot>> GetPilots(Guid sessionId);

    /// <summary>The session's timing; null until it's available.</summary>
    SessionTimingInformation? GetSessionTiming(Guid sessionId);

    /// <summary>The session's races in the order they started; null until they're available.</summary>
    IReadOnlyList<OpenPracticeRace>? GetSessionRaces(Guid sessionId);

    /// <summary>Some of a session's data changed. May be raised outside a component's render context.</summary>
    event Action<OpenPracticeResultsChange>? Changed;

    string GetSessionResultsHref(Guid sessionId);
    string GetPilotResultsHref(Guid sessionId, Guid pilotId);

    /// <summary>A UTC time in the session as it's shown on the pages: in the viewer's time zone on the client, the club's online.</summary>
    DateTime ToDisplayTime(Guid sessionId, DateTime utcTime);
}

/// <summary>A pilot in a session, for content a page adds about them.</summary>
public record OpenPracticePilotContext(OpenPracticeSession Session, Guid PilotId);
