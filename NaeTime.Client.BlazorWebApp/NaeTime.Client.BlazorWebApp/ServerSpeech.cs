using NaeTime.Announcer.Abstractions;
using System.Speech.Synthesis;

namespace NaeTime.Client.BlazorWebApp;

/// <summary>
/// Speaks announcements through the server's default audio device.
/// </summary>
public sealed class ServerSpeech : ISpeechProvider, IDisposable
{
    private readonly SpeechSynthesizer _synth;

    public ServerSpeech()
    {
        _synth = new SpeechSynthesizer();
        _synth.SetOutputToDefaultAudioDevice();
    }

    // The announcer awaits each announcement before the next, so speech never overlaps.
    public Task SpeakAsync(string text) => Task.Run(() => _synth.Speak(text));

    public void Dispose() => _synth.Dispose();
}
