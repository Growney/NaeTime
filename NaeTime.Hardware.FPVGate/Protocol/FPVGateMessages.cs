using NaeTime.Hardware.FPVGate.Models;
using System.Text.Json;

namespace NaeTime.Hardware.FPVGate.Protocol;

/// <summary>A pass the gate timed, at the RSSI peak of the fly through.</summary>
/// <param name="HardwareTime">The gate's clock (microseconds since it started) at the pass.</param>
/// <param name="Peak">The peak RSSI (0-255).</param>
internal readonly record struct FPVGatePass(byte Lane, ulong HardwareTime, byte Peak);

/// <summary>Every node's RSSI, sent 20 times a second (10 by older firmware).</summary>
/// <param name="Levels">Each node's RSSI (0-255). The multi-pilot gate sends the highest since the last message.</param>
/// <param name="Inside">Bit n is set while node n is inside the gate (between Enter At and Exit At).</param>
/// <param name="HardwareTime">The gate's clock when the readings were taken; only the multi-pilot gate sends it.</param>
/// <param name="PeakAges">
/// For each node, how many microseconds before <paramref name="HardwareTime"/> the first and the last sample at its level were (two
/// values per node, first then last). Only the multi-pilot gate sends them.
/// </param>
internal sealed record FPVGateRssi(byte[] Levels, uint Inside, ulong? HardwareTime, ulong[]? PeakAges)
{
    // A level held for longer than this isn't a peak from the last message's worth of samples (the node isn't being sampled,
    // e.g. it's off), so it's timed when the message was.
    private const ulong MaximumPeakAgeMicroseconds = 500_000;

    public bool IsInside(int lane) => lane < 32 && (Inside & (1u << lane)) != 0;

    /// <returns>
    /// When the node's reading was taken on the gate's clock: the middle of the samples at its level if the gate said when they were,
    /// otherwise when the message was. Null if the gate doesn't send times.
    /// </returns>
    public ulong? ReadingTime(int lane)
    {
        if (HardwareTime is not ulong messageTime)
        {
            return null;
        }
        if (PeakAges is null || PeakAges.Length < (lane * 2) + 2)
        {
            return messageTime;
        }

        ulong first = PeakAges[lane * 2];
        ulong last = PeakAges[(lane * 2) + 1];
        if (first > MaximumPeakAgeMicroseconds || last > first)
        {
            return messageTime;
        }

        ulong age = last + ((first - last) / 2);
        return age <= messageTime ? messageTime - age : messageTime;
    }
}

/// <summary>
/// Reads the JSON the gate sends: its /api/rh/info and /api/rh/node answers, and the rhPass and rhRssi server-sent events.
/// Anything the gate adds that isn't needed is ignored, and anything that doesn't make sense is treated as missing.
/// </summary>
internal static class FPVGateMessages
{
    // The ranges the firmware uses if a gate doesn't say
    private const int DefaultMinimumFrequency = 5645;
    private const int DefaultMaximumFrequency = 5945;

    public static FPVGateInfo ParseInfo(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("The gate's info isn't a JSON object");
        }

        List<FPVGateNode> nodes = [];
        if (root.TryGetProperty("nodes", out JsonElement nodesElement) && nodesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement node in nodesElement.EnumerateArray())
            {
                nodes.Add(ParseNode(node));
            }
        }

        string? version = root.TryGetProperty("version", out JsonElement versionElement) && versionElement.ValueKind != JsonValueKind.Null
            ? versionElement.ValueKind == JsonValueKind.String ? versionElement.GetString() : versionElement.GetRawText()
            : null;

        return new FPVGateInfo(
            GetInt(root, "api") ?? 1,
            version,
            GetInt(root, "minMhz") ?? DefaultMinimumFrequency,
            GetInt(root, "maxMhz") ?? DefaultMaximumFrequency,
            nodes);
    }

    /// <summary>A node as /api/rh/info lists it, or as /api/rh/node answers with what it stored.</summary>
    public static FPVGateNode ParseNode(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return ParseNode(document.RootElement);
    }

    private static FPVGateNode ParseNode(JsonElement node)
        => new(Math.Max(0, GetInt(node, "frequency") ?? 0), ToLevel(GetInt(node, "enter")), ToLevel(GetInt(node, "exit")));

    public static ulong ParseClock(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return GetUInt64(document.RootElement, "us") ?? throw new FormatException("The gate's clock answer has no time");
    }

    /// <returns>The pass, or null if it's not one that can be used.</returns>
    public static FPVGatePass? ParsePass(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || GetInt(root, "node") is not int node || node is < 0 or > byte.MaxValue || GetUInt64(root, "us") is not ulong time)
        {
            return null;
        }
        return new FPVGatePass((byte)node, time, ToLevel(GetInt(root, "peak")));
    }

    /// <returns>The readings, or null if they can't be used.</returns>
    public static FPVGateRssi? ParseRssi(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("rssi", out JsonElement rssi) || rssi.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        byte[] levels = new byte[Math.Min(rssi.GetArrayLength(), byte.MaxValue + 1)];
        int i = 0;
        foreach (JsonElement level in rssi.EnumerateArray())
        {
            if (i >= levels.Length)
            {
                break;
            }
            levels[i++] = ToLevel(level.TryGetInt32(out int value) ? value : 0);
        }

        // "levelPeakAge" is for the 0-255 levels used here; "peakAge" is for the full resolution ("raw") values, which peak at
        // nearly the same time, so it's used if a gate only sends that
        ulong[]? peakAges = null;
        if ((root.TryGetProperty("levelPeakAge", out JsonElement ages) || root.TryGetProperty("peakAge", out ages)) && ages.ValueKind == JsonValueKind.Array)
        {
            peakAges = ages.EnumerateArray().Select(x => x.TryGetUInt64(out ulong age) ? age : ulong.MaxValue).ToArray();
        }

        long inside = GetInt64(root, "in") ?? 0;
        return new FPVGateRssi(levels, (uint)(inside & uint.MaxValue), GetUInt64(root, "us"), peakAges);
    }

    private static byte ToLevel(int? value) => (byte)Math.Clamp(value ?? 0, byte.MinValue, byte.MaxValue);

    private static int? GetInt(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : null;

    private static long? GetInt64(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long result) ? result : null;

    private static ulong? GetUInt64(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out ulong result) ? result : null;
}
