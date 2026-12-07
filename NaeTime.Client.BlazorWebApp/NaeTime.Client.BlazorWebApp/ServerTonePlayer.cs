using NaeTime.Announcer.Abstractions;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NaeTime.Client.BlazorWebApp;

/// <summary>
/// Plays tones through the server's default audio device.
/// <para>
/// The device is opened once and every tone is rendered and prepared up front, so playing a tone is a single
/// waveOutWrite. That keeps the delay between being asked to play and the tone being heard short and consistent,
/// which matters for the race start tone. Any delay that remains can be compensated for with the
/// <c>Announcer:ToneOutputLatencyMs</c> setting.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ServerTonePlayer : ITonePlayer, IDisposable
{
    private const int SampleRate = 44100;
    private const uint WaveMapper = uint.MaxValue;
    private const int WaveHeaderInQueue = 0x10;

    private record ToneShape(double FrequencyHz, TimeSpan Duration);

    private static readonly Dictionary<RaceTone, ToneShape> _tones = new()
    {
        { RaceTone.Countdown, new ToneShape(880, TimeSpan.FromMilliseconds(200)) },
        { RaceTone.Start, new ToneShape(1760, TimeSpan.FromMilliseconds(800)) },
        { RaceTone.Holeshot, new ToneShape(1320, TimeSpan.FromMilliseconds(120)) },
    };

    private readonly ILogger<ServerTonePlayer> _logger;
    private readonly object _lock = new();
    private readonly Dictionary<RaceTone, IntPtr> _headers = new();
    private readonly List<IntPtr> _allocations = new();
    private IntPtr _device;

    public TimeSpan OutputLatency { get; }

    public ServerTonePlayer(IConfiguration configuration, ILogger<ServerTonePlayer> logger)
    {
        _logger = logger;
        OutputLatency = TimeSpan.FromMilliseconds(Math.Max(0, configuration.GetValue("Announcer:ToneOutputLatencyMs", 0)));

        WaveFormat format = new()
        {
            FormatTag = 1, // PCM
            Channels = 1,
            SamplesPerSec = SampleRate,
            BitsPerSample = 16,
            BlockAlign = 2,
            AvgBytesPerSec = SampleRate * 2,
        };

        int result = waveOutOpen(out _device, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, 0);
        if (result != 0)
        {
            _device = IntPtr.Zero;
            _logger.LogWarning("Unable to open the audio device for tones (MMRESULT {Result}); race tones won't be played", result);
            return;
        }

        foreach ((RaceTone tone, ToneShape shape) in _tones)
        {
            _headers[tone] = PrepareTone(shape);
        }
    }

    public void Play(RaceTone tone)
    {
        lock (_lock)
        {
            if (_device == IntPtr.Zero || !_headers.TryGetValue(tone, out IntPtr header))
            {
                return;
            }

            // Buffers play one after another, so stop anything still sounding rather than let it delay this tone.
            // A header still in the queue also can't be written again until it's returned.
            if (_headers.Values.Any(IsInQueue))
            {
                waveOutReset(_device);
            }

            int result = waveOutWrite(_device, header, (uint)Marshal.SizeOf<WaveHeader>());
            if (result != 0)
            {
                _logger.LogWarning("Unable to play {Tone} tone (MMRESULT {Result})", tone, result);
            }
        }
    }

    private IntPtr PrepareTone(ToneShape shape)
    {
        byte[] samples = RenderTone(shape);

        IntPtr data = Marshal.AllocHGlobal(samples.Length);
        _allocations.Add(data);
        Marshal.Copy(samples, 0, data, samples.Length);

        IntPtr header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
        _allocations.Add(header);
        Marshal.StructureToPtr(new WaveHeader { Data = data, BufferLength = (uint)samples.Length }, header, false);

        int result = waveOutPrepareHeader(_device, header, (uint)Marshal.SizeOf<WaveHeader>());
        if (result != 0)
        {
            _logger.LogWarning("Unable to prepare tone (MMRESULT {Result})", result);
        }
        return header;
    }

    /// <summary>
    /// A sine wave, starting at full volume almost immediately so it's heard on time, with a short fade out so it doesn't click.
    /// </summary>
    private static byte[] RenderTone(ToneShape shape)
    {
        const double amplitude = 0.6;
        int sampleCount = (int)(SampleRate * shape.Duration.TotalSeconds);
        int attackSamples = SampleRate / 1000 * 2;
        int releaseSamples = SampleRate / 1000 * 15;

        byte[] buffer = new byte[sampleCount * 2];
        for (int i = 0; i < sampleCount; i++)
        {
            double envelope = Math.Min(1.0, Math.Min((double)i / attackSamples, (double)(sampleCount - i) / releaseSamples));
            short sample = (short)(Math.Sin(2 * Math.PI * shape.FrequencyHz * i / SampleRate) * amplitude * envelope * short.MaxValue);
            buffer[i * 2] = (byte)sample;
            buffer[i * 2 + 1] = (byte)(sample >> 8);
        }
        return buffer;
    }

    private static bool IsInQueue(IntPtr header)
        => (Marshal.ReadInt32(header, Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags)).ToInt32()) & WaveHeaderInQueue) != 0;

    public void Dispose()
    {
        lock (_lock)
        {
            if (_device != IntPtr.Zero)
            {
                waveOutReset(_device);
                foreach (IntPtr header in _headers.Values)
                {
                    waveOutUnprepareHeader(_device, header, (uint)Marshal.SizeOf<WaveHeader>());
                }
                waveOutClose(_device);
                _device = IntPtr.Zero;
            }

            foreach (IntPtr allocation in _allocations)
            {
                Marshal.FreeHGlobal(allocation);
            }
            _allocations.Clear();
            _headers.Clear();
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public short FormatTag;
        public short Channels;
        public int SamplesPerSec;
        public int AvgBytesPerSec;
        public short BlockAlign;
        public short BitsPerSample;
        public short Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr device, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, uint headerSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, uint headerSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr device, IntPtr header, uint headerSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr device);
}
