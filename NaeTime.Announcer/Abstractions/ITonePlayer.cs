namespace NaeTime.Announcer.Abstractions;

public enum RaceTone
{
    /// <summary>The tone for each of the final seconds counting down to a race start.</summary>
    Countdown,
    /// <summary>The race start; a different pitch to the countdown.</summary>
    Start,
    /// <summary>A pilot passing the lap gate for the first time in a race.</summary>
    Holeshot,
}

/// <summary>
/// Plays short tones. Playing must start as soon as possible as callers time tones to the moment they should be heard.
/// </summary>
public interface ITonePlayer
{
    /// <summary>
    /// How long a tone takes to be heard once played. Callers play time critical tones this much early.
    /// </summary>
    TimeSpan OutputLatency { get; }

    /// <summary>
    /// Starts playing the tone without waiting for it to finish.
    /// </summary>
    void Play(RaceTone tone);
}
