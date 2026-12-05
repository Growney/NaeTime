namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// Helpers for lane pass colours, which are carried as 0xRRGGBB with 0 meaning "no flash".
/// </summary>
internal static class PassColour
{
    /// <summary>
    /// How long the node flashes the pass colour for.
    /// </summary>
    public const ushort FlashDurationMs = 3000;

    /// <summary>
    /// Reported in place of a lane's colour when the node flashes for a different duration than <see cref="FlashDurationMs"/>.
    /// It is outside the 0xRRGGBB range so it never matches a requested colour, which makes the resync re-send the lane's colour with the current duration.
    /// </summary>
    public const uint OutdatedFlashDuration = 0x01000000;

    /// <summary>
    /// The colour to report for a lane given what the node says it is flashing.
    /// </summary>
    public static uint FromNode(byte red, byte green, byte blue, ushort flashDurationMs)
    {
        uint colour = FromRgb(red, green, blue);
        if (colour == 0 || flashDurationMs == 0)
        {
            // Nothing is shown on a pass
            return 0;
        }

        return flashDurationMs == FlashDurationMs ? colour : OutdatedFlashDuration;
    }

    public static uint FromRgb(byte red, byte green, byte blue) => ((uint)red << 16) | ((uint)green << 8) | blue;

    public static (byte Red, byte Green, byte Blue) ToRgb(uint colour) => ((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
}
