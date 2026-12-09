using NaeTime.Bytes;
using NaeTime.Command.Abstractions;

namespace NaeTime.Hardware.Node.Esp32;

/// <summary>A lane's pass detection settings as reported by the node.</summary>
public record NaeTimeNodeLaneDetection(byte Lane, NodeDetectionSettings Settings);

/// <summary>Reading and writing the 13 setting bytes of CONFIGURE_LANE_DETECTION / REQUEST_LANE_DETECTION.</summary>
internal static class NodeDetectionSettingsFormat
{
    public const int Size = 13;

    public static void Write(BinaryWriter writer, NodeDetectionSettings settings)
    {
        writer.Write((byte)(settings.IsAutomatic ? 1 : 0));
        writer.Write(settings.EntryPercent);
        writer.Write(settings.ExitPercent);
        writer.Write(settings.AcceptPercent);
        writer.Write(settings.TimingPercent);
        writer.Write(settings.MinimumPeakHeight);
        writer.Write(settings.PoweredMargin);
        writer.Write(settings.FlyingMovement);
        writer.Write(settings.MergeMilliseconds);
    }

    public static NodeDetectionSettings Read(ref ReadOnlySpanReader<byte> reader)
    {
        bool isAutomatic = reader.ReadByte() != 0;
        byte entryPercent = reader.ReadByte();
        byte exitPercent = reader.ReadByte();
        byte acceptPercent = reader.ReadByte();
        byte timingPercent = reader.ReadByte();
        ushort minimumPeakHeight = reader.ReadUInt16();
        ushort poweredMargin = reader.ReadUInt16();
        ushort flyingMovement = reader.ReadUInt16();
        ushort mergeMilliseconds = reader.ReadUInt16();
        return new NodeDetectionSettings(isAutomatic, entryPercent, exitPercent, acceptPercent, timingPercent, minimumPeakHeight, poweredMargin, flyingMovement, mergeMilliseconds);
    }
}

/// <summary>Why the node didn't count a peak as a pass (PeakVerdict in the firmware).</summary>
public enum NodePeakVerdict : byte
{
    Accepted = 0,
    TooSmall = 1,
    BelowTypical = 2,
    TooLong = 3,
}

/// <summary>A peak the node found on a lane, counted as a pass or not. Times are the node's clock (microseconds since it booted).</summary>
/// <param name="PassTime">The pass time the node worked out (the middle of the time RSSI was near the peak).</param>
public record NodePeak(byte Lane, NodePeakVerdict Verdict, ulong StartTime, ulong EndTime, ulong PassTime, ulong PeakTime, ushort Peak, ushort Floor, ushort Typical, uint BootId, DateTime ReceivedUtcTime);

/// <summary>What the node's pass detection sees on a lane (see LANE_DETECTION_STATUS).</summary>
/// <param name="Activity">0 empty, 1 drone powered, 2 flying, 3 passing.</param>
/// <param name="Flags">Bit 0 learning, bit 1 manual thresholds, bit 2 test detection running.</param>
/// <param name="Time">The node's clock (microseconds since it booted) when it sent the status.</param>
public readonly record struct NodeLaneDetectionStatus(byte Lane, byte Activity, byte Flags, ushort Empty, ushort Floor, ushort Noise, ushort Movement, ushort Typical, ushort Entry, ushort Exit, ushort Peak, ulong Time, uint BootId, DateTime ReceivedUtcTime);
