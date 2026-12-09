namespace NaeTime.Query.Abstractions.Models;

/// <summary>
/// How RSSI readings are kept, and how much space they take up.
/// </summary>
/// <param name="PracticeBufferLength">How long open practice readings (those not part of a race) are kept for.</param>
/// <param name="DatabaseSizeBytes">The size of the RSSI database on disk, including its write-ahead log.</param>
public record RssiStorage(TimeSpan PracticeBufferLength, long DatabaseSizeBytes)
{
    public static readonly TimeSpan DefaultPracticeBufferLength = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan MinimumPracticeBufferLength = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaximumPracticeBufferLength = TimeSpan.FromHours(24);
}
