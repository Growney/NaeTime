using NaeTime.Announcer.Abstractions;

namespace NaeTime.Announcer;

/// <summary>
/// For hosts with no way to play tones.
/// </summary>
public sealed class NullTonePlayer : ITonePlayer
{
    public TimeSpan OutputLatency => TimeSpan.Zero;

    public void Play(RaceTone tone)
    {
    }
}
