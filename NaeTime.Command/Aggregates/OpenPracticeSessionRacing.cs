using EventDbLite.Aggregates;
using NaeTime.Events.Domain;
using System.ComponentModel.DataAnnotations;

namespace NaeTime.Command.Aggregates;

/// <summary>
/// The impromptu races run in an open practice session. Keyed by the session so only one race can be in progress at a time.
/// </summary>
public class OpenPracticeSessionRacing : AggregateRoot<Guid>
{
    /// <summary>The shortest countdown allowed: the final count down from five needs at least five seconds.</summary>
    public static readonly TimeSpan MinimumCountdown = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaximumCountdown = TimeSpan.FromMinutes(10);

    private Guid? _raceId;
    private bool _isInProgress;
    private DateTime _startUtcTime;

    public OpenPracticeSessionRacing()
    {

    }
    public OpenPracticeSessionRacing(Guid sessionId)
    {
        Id = sessionId;
    }

    public void StartRace(Guid raceId, IReadOnlyList<OpenPracticeRaceLaneConfiguration> lanes, uint lapCount, TimeSpan countdown, long nowSoftwareTime, DateTime nowUtcTime)
    {
        ThrowIfIdNotSet();
        if (_isInProgress)
        {
            throw new InvalidOperationException("A race is already in progress in this session.");
        }
        if (raceId == _raceId)
        {
            throw new InvalidOperationException("This race has already been run.");
        }
        if (lanes.Count == 0)
        {
            throw new ValidationException("A race needs at least one lane.");
        }
        if (lanes.Select(x => x.Lane).Distinct().Count() != lanes.Count)
        {
            throw new ValidationException("Each lane can only be used once in a race.");
        }
        if (lanes.Select(x => x.PilotId).Distinct().Count() != lanes.Count)
        {
            throw new ValidationException("Each pilot can only race in one lane.");
        }
        if (lanes.Select(x => x.FrequencyInMHz).Distinct().Count() != lanes.Count)
        {
            throw new ValidationException("Each lane in a race needs its own frequency.");
        }
        if (lanes.Any(x => x.MinimumLapTime <= TimeSpan.Zero || x.MaximumLapTime <= TimeSpan.Zero))
        {
            throw new ValidationException("Lap time limits must be greater than zero.");
        }
        if (lanes.Any(x => x.MinimumLapTime >= x.MaximumLapTime))
        {
            throw new ValidationException("A pilot's minimum lap time must be less than their maximum.");
        }
        if (lapCount == 0)
        {
            throw new ValidationException("A race needs at least one lap.");
        }
        if (countdown < MinimumCountdown || countdown > MaximumCountdown)
        {
            throw new ValidationException($"The countdown must be between {MinimumCountdown.TotalSeconds} seconds and {MaximumCountdown.TotalMinutes} minutes.");
        }

        Raise(new OpenPracticeRaceConfigured(Id, raceId, lanes, lapCount));
        Raise(new OpenPracticeRaceCountdownStarted(Id, raceId, countdown, nowSoftwareTime + (long)countdown.TotalMilliseconds, nowUtcTime + countdown));
    }
    private void When(OpenPracticeRaceConfigured configured)
    {
        Id = configured.SessionId;
        _raceId = configured.RaceId;
        _isInProgress = true;
    }
    private void When(OpenPracticeRaceCountdownStarted started)
    {
        _startUtcTime = started.StartUtcTime;
    }

    /// <summary>
    /// Finishes the race, so laps completed from now on don't count towards it. Finishing a race that hasn't started yet cancels it.
    /// </summary>
    public void FinishRace(Guid raceId, DateTime nowUtcTime)
    {
        ThrowIfIdNotSet();
        if (!_isInProgress || _raceId != raceId)
        {
            return;
        }
        if (nowUtcTime < _startUtcTime)
        {
            Raise(new OpenPracticeRaceCancelled(Id, raceId, nowUtcTime));
            return;
        }
        Raise(new OpenPracticeRaceFinished(Id, raceId, nowUtcTime));
    }
    private void When(OpenPracticeRaceFinished _)
    {
        _isInProgress = false;
    }

    public void CancelRace(Guid raceId, DateTime nowUtcTime)
    {
        ThrowIfIdNotSet();
        if (!_isInProgress || _raceId != raceId)
        {
            return;
        }
        Raise(new OpenPracticeRaceCancelled(Id, raceId, nowUtcTime));
    }
    private void When(OpenPracticeRaceCancelled _)
    {
        _isInProgress = false;
    }
}
