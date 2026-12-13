using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace NaeTime.Hardware.FPVGate.Simulator;

public sealed class GateOptions
{
    /// <summary>1 simulates the RX5808 gate; 2-8 the multi-pilot (C5) gate.</summary>
    public int Nodes { get; set; } = 1;
    public double LapMinSeconds { get; set; } = 8;
    public double LapMaxSeconds { get; set; } = 20;
}

/// <summary>
/// A pretend FPVGate. Each node has a pilot who flies through every LapMinSeconds-LapMaxSeconds. RSSI is sampled every millisecond: a
/// noisy floor with a bump at each fly through. A pass is timed as the firmware does it: it starts when RSSI rises above Enter At,
/// and ends once RSSI has stayed below Exit At for 300 ms, timed at the RSSI peak. So the node settings change what is detected.
/// Passes are only sent while the clock has been asked for in the last 15 seconds, as the real gate does.
/// </summary>
public sealed class SimulatedGate : BackgroundService
{
    public const int MinimumFrequency = 5645;
    public const int MaximumFrequency = 5945;
    private static readonly int[] _raceband = [5658, 5695, 5732, 5769, 5806, 5843, 5880, 5917];

    private const long SampleIntervalUs = 1_000;
    private const long LinkTimeoutUs = 15_000_000;
    private const long ExitDelayUs = 300_000;
    private static readonly TimeSpan _messageInterval = TimeSpan.FromMilliseconds(50);

    // RSSI is simulated at the multi-pilot gate's raw resolution (0-1023); the level reported and compared with Enter At and Exit At
    // is that divided by 4 (0-255)
    private const double FloorRaw = 180;
    private const double NoiseRaw = 60;
    private const double Smoothing = 0.15;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Lock _lock = new();
    private readonly Random _random = new();
    private readonly List<Channel<string>> _subscribers = [];
    private readonly Node[] _nodes;
    private readonly long _lapMinUs;
    private readonly long _lapMaxUs;
    private readonly ILogger<SimulatedGate> _logger;

    private long _lastSampleUs;
    private long _lastClockRequestUs = -LinkTimeoutUs;
    private bool _wasLinked;

    public SimulatedGate(IOptions<GateOptions> options, ILogger<SimulatedGate> logger)
    {
        _logger = logger;
        GateOptions settings = options.Value;
        _lapMinUs = (long)(Math.Max(2, settings.LapMinSeconds) * 1_000_000);
        _lapMaxUs = Math.Max(_lapMinUs, (long)(settings.LapMaxSeconds * 1_000_000));

        int count = Math.Clamp(settings.Nodes, 1, _raceband.Length);
        _nodes = new Node[count];
        for (int i = 0; i < count; i++)
        {
            _nodes[i] = new Node(i, _raceband[i]);
            _nodes[i].NextFlyBy = CreateFlyBy(NextRandom(2_000_000, _lapMaxUs));
        }
    }

    public bool IsMultiPilot => _nodes.Length > 1;

    /// <summary>The gate's clock: microseconds since it started.</summary>
    public long NowUs => _clock.Elapsed.Ticks / TimeSpan.TicksPerMicrosecond;

    public JsonObject GetInfo()
    {
        lock (_lock)
        {
            JsonObject info = new()
            {
                ["api"] = 2,
                ["version"] = "1.9.0-sim",
                ["board"] = "Simulator",
                ["radio"] = IsMultiPilot ? "C5" : "RX5808",
                ["rssiMax"] = 255,
            };
            if (IsMultiPilot)
            {
                info["rawMax"] = 1023;
            }
            info["minMhz"] = MinimumFrequency;
            info["maxMhz"] = MaximumFrequency;
            info["nodes"] = new JsonArray([.. _nodes.Select(x => (JsonNode)NodeJson(x, includeName: true))]);
            info["us"] = NowUs;
            return info;
        }
    }

    /// <summary>Answers a clock request, which also links the gate so it sends passes.</summary>
    public long ReadClock()
    {
        long now = NowUs;
        Volatile.Write(ref _lastClockRequestUs, now);
        return now;
    }

    /// <returns>The node as stored, or null if there's no such node.</returns>
    public JsonObject? SetNode(int index, int? frequency, int? enter, int? exit)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _nodes.Length)
            {
                return null;
            }
            Node node = _nodes[index];

            if (frequency is int mhz)
            {
                if (mhz == 0 && !IsMultiPilot)
                {
                    // The single receiver gate ignores 0 and stays where it was
                }
                else if (mhz != 0 && (mhz < MinimumFrequency || mhz > MaximumFrequency))
                {
                    _logger.LogWarning("Node {Node}: {Frequency} MHz is outside {Min}-{Max} MHz, ignored", index, mhz, MinimumFrequency, MaximumFrequency);
                }
                else
                {
                    node.Frequency = mhz;
                }
            }
            if (enter is int e)
            {
                node.Enter = Math.Clamp(e, 0, 255);
            }
            if (exit is int x)
            {
                node.Exit = Math.Clamp(x, 0, 255);
            }
            if (node.Frequency == 0)
            {
                node.ResetDetection();
            }

            _logger.LogInformation("Node {Node} set: {Frequency}, enter {Enter}, exit {Exit}", index,
                node.Frequency == 0 ? "off" : $"{node.Frequency} MHz", node.Enter, node.Exit);
            return NodeJson(node, includeName: false);
        }
    }

    /// <summary>Has the node's pilot fly through as soon as possible.</summary>
    /// <returns>When the peak will be on the gate's clock, or null if there's no such node.</returns>
    public long? TriggerFlyBy(int index)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _nodes.Length)
            {
                return null;
            }
            Node node = _nodes[index];
            long now = NowUs;
            if (node.NextFlyBy.StartUs <= now)
            {
                // Already flying through
                return node.NextFlyBy.CentreUs;
            }

            FlyBy flyBy = CreateFlyBy(0);
            node.NextFlyBy = flyBy with { CentreUs = now + flyBy.HalfWidthUs + 100_000 };
            return node.NextFlyBy.CentreUs;
        }
    }

    public string Describe()
    {
        lock (_lock)
        {
            string nodes = string.Join(Environment.NewLine, _nodes.Select(x =>
                $"  node {x.Index}: {(x.Frequency == 0 ? "off" : $"{x.Frequency} MHz")}, enter {x.Enter}, exit {x.Exit}"));
            return $"""
                FPVGate simulator ({(IsMultiPilot ? "multi-pilot" : "single receiver")}), clock {NowUs / 1e6:F3} s
                Linked (clock asked for in the last 15 s): {(IsLinked(NowUs) ? "yes" : "no")}
                Event streams open: {_subscribers.Count}
                {nodes}

                POST /sim/flyby?node=0 to have a pilot fly through now.
                """;
        }
    }

    public Subscription Subscribe()
    {
        Channel<string> channel = Channel.CreateBounded<string>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        lock (_lock)
        {
            _subscribers.Add(channel);
            _logger.LogInformation("Event stream opened ({Count} open)", _subscribers.Count);
        }
        return new Subscription(this, channel);
    }

    private void Unsubscribe(Channel<string> channel)
    {
        lock (_lock)
        {
            if (_subscribers.Remove(channel))
            {
                _logger.LogInformation("Event stream closed ({Count} open)", _subscribers.Count);
            }
        }
        channel.Writer.TryComplete();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _lastSampleUs = NowUs;
        _logger.LogInformation("Simulating a {Kind} FPVGate with {Count} node(s)", IsMultiPilot ? "multi-pilot" : "single receiver", _nodes.Length);

        using PeriodicTimer timer = new(_messageInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Tick();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool IsLinked(long now) => now - Volatile.Read(ref _lastClockRequestUs) < LinkTimeoutUs;

    /// <summary>Samples every node up to now, then sends any passes and one RSSI message.</summary>
    private void Tick()
    {
        lock (_lock)
        {
            long now = NowUs;
            bool linked = IsLinked(now);
            if (linked && !_wasLinked)
            {
                _logger.LogInformation("Linked: passes will be sent");
            }
            else if (!linked && _wasLinked)
            {
                _logger.LogInformation("Unlinked: the clock hasn't been asked for in 15 s, so passes won't be sent");
            }
            _wasLinked = linked;

            // Catch up at most a second, e.g. after a pause in a debugger
            long t = Math.Max(_lastSampleUs, now - 1_000_000);
            if (t + SampleIntervalUs > now)
            {
                return;
            }

            while (t + SampleIntervalUs <= now)
            {
                t += SampleIntervalUs;
                foreach (Node node in _nodes)
                {
                    if (Sample(node, t) is Pass pass)
                    {
                        _logger.LogInformation("Node {Node} pass: peak {Peak} at {Time:F3} s{Suffix}", node.Index, pass.Peak, pass.TimeUs / 1e6,
                            linked ? string.Empty : " (not sent: not linked)");
                        if (linked)
                        {
                            Broadcast("rhPass", PassJson(node, pass));
                        }
                    }
                }
            }
            _lastSampleUs = t;

            Broadcast("rhRssi", RssiJson(t));
        }
    }

    private Pass? Sample(Node node, long t)
    {
        FlyBy flyBy = node.NextFlyBy;
        if (t > flyBy.EndUs)
        {
            node.NextFlyBy = flyBy = CreateFlyBy(Math.Max(flyBy.CentreUs + NextRandom(_lapMinUs, _lapMaxUs), t));
        }

        if (node.Frequency == 0)
        {
            // Off: not sampled
            node.Raw = FloorRaw;
            return null;
        }

        double target = FloorRaw;
        double offset = t - flyBy.CentreUs;
        if (Math.Abs(offset) < flyBy.HalfWidthUs)
        {
            target += (flyBy.PeakRaw - FloorRaw) * Math.Exp(-(offset * offset) / (2 * flyBy.SigmaUs * flyBy.SigmaUs));
        }
        node.Raw += (target + (Gaussian() * NoiseRaw) - node.Raw) * Smoothing;

        int raw = Math.Clamp((int)Math.Round(node.Raw), 0, 1023);
        int level = raw / 4;
        node.Record(raw, level, t);

        if (!node.Inside)
        {
            if (level > node.Enter)
            {
                node.Inside = true;
                node.PeakLevel = level;
                node.PeakRaw = raw;
                node.PeakFirstUs = node.PeakLastUs = t;
                node.BelowExitSinceUs = null;
            }
            return null;
        }

        if (level > node.PeakLevel)
        {
            node.PeakLevel = level;
            node.PeakFirstUs = node.PeakLastUs = t;
        }
        else if (level == node.PeakLevel)
        {
            node.PeakLastUs = t;
        }
        node.PeakRaw = Math.Max(node.PeakRaw, raw);

        if (level >= node.Exit)
        {
            node.BelowExitSinceUs = null;
            return null;
        }

        node.BelowExitSinceUs ??= t;
        if (t - node.BelowExitSinceUs < ExitDelayUs)
        {
            return null;
        }

        node.Inside = false;
        node.BelowExitSinceUs = null;
        return new Pass(node.PeakFirstUs + ((node.PeakLastUs - node.PeakFirstUs) / 2), node.PeakLevel, node.PeakRaw);
    }

    private JsonObject PassJson(Node node, Pass pass)
    {
        JsonObject json = new()
        {
            ["node"] = node.Index,
            ["us"] = pass.TimeUs,
            ["peak"] = pass.Peak,
        };
        if (IsMultiPilot)
        {
            json["rawPeak"] = pass.RawPeak;
        }
        return json;
    }

    /// <summary>
    /// The single receiver gate sends its latest reading. The multi-pilot gate sends each node's highest since the last message, with
    /// how long before "us" the first and last samples at that level were.
    /// </summary>
    private JsonObject RssiJson(long t)
    {
        if (!IsMultiPilot)
        {
            Node node = _nodes[0];
            node.ResetWindow();
            return new JsonObject
            {
                ["rssi"] = new JsonArray(node.LastLevel),
                ["in"] = 0,
            };
        }

        JsonArray levels = [];
        JsonArray raws = [];
        JsonArray peakAges = [];
        JsonArray levelPeakAges = [];
        long inside = 0;
        foreach (Node node in _nodes)
        {
            if (node.WindowLevel < 0)
            {
                // Not sampled since the last message (off): its last reading, which has got old
                levels.Add(0);
                raws.Add(0);
                peakAges.Add(t - node.LastSampleUs);
                peakAges.Add(t - node.LastSampleUs);
                levelPeakAges.Add(t - node.LastSampleUs);
                levelPeakAges.Add(t - node.LastSampleUs);
            }
            else
            {
                levels.Add(node.WindowLevel);
                raws.Add(node.WindowRaw);
                peakAges.Add(t - node.WindowRawFirstUs);
                peakAges.Add(t - node.WindowRawLastUs);
                levelPeakAges.Add(t - node.WindowLevelFirstUs);
                levelPeakAges.Add(t - node.WindowLevelLastUs);
            }
            if (node.Inside)
            {
                inside |= 1L << node.Index;
            }
            node.ResetWindow();
        }

        return new JsonObject
        {
            ["rssi"] = levels,
            ["raw"] = raws,
            ["us"] = t,
            ["peakAge"] = peakAges,
            ["levelPeakAge"] = levelPeakAges,
            ["in"] = inside,
        };
    }

    private static JsonObject NodeJson(Node node, bool includeName)
    {
        JsonObject json = includeName ? new JsonObject() : new JsonObject { ["node"] = node.Index };
        json["frequency"] = node.Frequency;
        json["enter"] = node.Enter;
        json["exit"] = node.Exit;
        if (includeName)
        {
            json["name"] = $"Node {node.Index + 1}";
        }
        return json;
    }

    /// <summary>Sends an event to every open stream, framed as ESPAsyncWebServer frames it (CRLF line endings).</summary>
    private void Broadcast(string name, JsonObject data)
    {
        string message = $"event: {name}\r\ndata: {data.ToJsonString()}\r\n\r\n";
        foreach (Channel<string> subscriber in _subscribers)
        {
            subscriber.Writer.TryWrite(message);
        }
    }

    private FlyBy CreateFlyBy(long centreUs)
    {
        double sigmaUs = NextRandom(60_000, 140_000);
        double peakRaw = NextRandom(560, 860);
        return new FlyBy(centreUs, sigmaUs, peakRaw);
    }

    private long NextRandom(long min, long max) => min + (long)(_random.NextDouble() * (max - min));

    private double Gaussian()
    {
        double u1 = 1.0 - _random.NextDouble();
        double u2 = _random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private readonly record struct Pass(long TimeUs, int Peak, int RawPeak);

    /// <summary>A pilot flying through: a bell shaped bump in RSSI peaking at the centre.</summary>
    private readonly record struct FlyBy(long CentreUs, double SigmaUs, double PeakRaw)
    {
        public long HalfWidthUs => (long)(SigmaUs * 4);
        public long StartUs => CentreUs - HalfWidthUs;
        public long EndUs => CentreUs + HalfWidthUs;
    }

    private sealed class Node(int index, int frequency)
    {
        public int Index { get; } = index;
        public int Frequency { get; set; } = frequency;
        public int Enter { get; set; } = 120;
        public int Exit { get; set; } = 90;
        public FlyBy NextFlyBy { get; set; }

        public double Raw { get; set; } = FloorRaw;
        public int LastLevel { get; private set; }
        public long LastSampleUs { get; private set; }

        // The pass being timed
        public bool Inside { get; set; }
        public int PeakLevel { get; set; }
        public int PeakRaw { get; set; }
        public long PeakFirstUs { get; set; }
        public long PeakLastUs { get; set; }
        public long? BelowExitSinceUs { get; set; }

        // The highest readings since the last RSSI message, and when the first and last samples at them were
        public int WindowLevel { get; private set; } = -1;
        public long WindowLevelFirstUs { get; private set; }
        public long WindowLevelLastUs { get; private set; }
        public int WindowRaw { get; private set; } = -1;
        public long WindowRawFirstUs { get; private set; }
        public long WindowRawLastUs { get; private set; }

        public void Record(int raw, int level, long t)
        {
            LastLevel = level;
            LastSampleUs = t;

            if (level > WindowLevel)
            {
                WindowLevel = level;
                WindowLevelFirstUs = WindowLevelLastUs = t;
            }
            else if (level == WindowLevel)
            {
                WindowLevelLastUs = t;
            }

            if (raw > WindowRaw)
            {
                WindowRaw = raw;
                WindowRawFirstUs = WindowRawLastUs = t;
            }
            else if (raw == WindowRaw)
            {
                WindowRawLastUs = t;
            }
        }

        public void ResetWindow()
        {
            WindowLevel = -1;
            WindowRaw = -1;
        }

        public void ResetDetection()
        {
            Inside = false;
            BelowExitSinceUs = null;
        }
    }

    public sealed class Subscription(SimulatedGate gate, Channel<string> channel) : IDisposable
    {
        public ChannelReader<string> Reader => channel.Reader;

        public void Dispose() => gate.Unsubscribe(channel);
    }
}
