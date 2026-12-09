using System.Globalization;
using Microsoft.Data.Sqlite;
using NaeTime.Hardware;
using LaneDetectionHistory = NaeTime.Query.Abstractions.Models.LaneDetectionHistory;
using QueryModels = NaeTime.Query.Abstractions.Models;
using QueryRssiValue = NaeTime.Query.Abstractions.Models.RssiValue;
using RaceRssiSummary = NaeTime.Query.Abstractions.Models.RaceRssiSummary;
using RssiPeriod = NaeTime.Query.Abstractions.Models.RssiPeriod;

namespace NaeTime.Client.BlazorWebApp.Rssi;

/// <summary>
/// An RSSI reading to store. Readings with a <paramref name="RaceId"/> are kept until the race's readings are deleted; the rest
/// are the session's rolling open practice buffer.
/// </summary>
internal readonly record struct RecordedRssi(Guid SessionId, Guid? RaceId, RssiValue Value);

/// <summary>A timer's pass detection levels to store, kept like <see cref="RecordedRssi"/>.</summary>
internal readonly record struct RecordedDetection(Guid SessionId, Guid? RaceId, LaneDetectionState Value);

/// <summary>A peak a timer found (a pass or a rejected peak) to store, kept like <see cref="RecordedRssi"/>.</summary>
internal readonly record struct RecordedPeak(Guid SessionId, Guid? RaceId, LanePeak Value);

/// <summary>
/// Stores RSSI readings in their own SQLite database, away from the event store, so their volume of writes and deletes never
/// holds up events being stored.
/// </summary>
internal sealed class RssiStore
{
    private const string _databaseFile = "rssi.db";

    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = _databaseFile,
        Mode = SqliteOpenMode.ReadWriteCreate,
    }.ToString();

    public void Initialise()
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        // Incremental auto vacuum (only takes effect on a new database) lets deleting a race's readings give the space back.
        // WAL lets the readings be reviewed while new ones are written.
        command.CommandText =
            @"PRAGMA auto_vacuum = INCREMENTAL;
              PRAGMA journal_mode = WAL;
              CREATE TABLE IF NOT EXISTS RssiReadings (
                  Id INTEGER PRIMARY KEY,
                  SessionId BLOB NOT NULL,
                  RaceId BLOB NULL,
                  TimerId BLOB NOT NULL,
                  Lane INTEGER NOT NULL,
                  Rssi REAL NOT NULL,
                  ClockEpoch INTEGER NULL,
                  HardwareTime INTEGER NULL,
                  UtcTicks INTEGER NOT NULL
              );
              CREATE INDEX IF NOT EXISTS IX_RssiReadings_RaceId_UtcTicks ON RssiReadings (RaceId, UtcTicks);
              DROP INDEX IF EXISTS IX_RssiReadings_SessionId_RaceId_UtcTicks;
              CREATE INDEX IF NOT EXISTS IX_RssiReadings_SessionId_Lane_UtcTicks ON RssiReadings (SessionId, Lane, UtcTicks);
              CREATE TABLE IF NOT EXISTS DetectionLevels (
                  Id INTEGER PRIMARY KEY,
                  SessionId BLOB NOT NULL,
                  RaceId BLOB NULL,
                  TimerId BLOB NOT NULL,
                  Lane INTEGER NOT NULL,
                  Activity INTEGER NOT NULL,
                  Flags INTEGER NOT NULL,
                  Empty INTEGER NOT NULL,
                  Floor INTEGER NOT NULL,
                  Noise INTEGER NOT NULL,
                  Movement INTEGER NOT NULL,
                  Typical INTEGER NOT NULL,
                  Entry INTEGER NOT NULL,
                  Exit INTEGER NOT NULL,
                  Peak INTEGER NOT NULL,
                  ClockEpoch INTEGER NULL,
                  HardwareTime INTEGER NULL,
                  UtcTicks INTEGER NOT NULL
              );
              CREATE INDEX IF NOT EXISTS IX_DetectionLevels_RaceId_UtcTicks ON DetectionLevels (RaceId, UtcTicks);
              CREATE INDEX IF NOT EXISTS IX_DetectionLevels_SessionId_Lane_UtcTicks ON DetectionLevels (SessionId, Lane, UtcTicks);
              CREATE TABLE IF NOT EXISTS DetectionPeaks (
                  Id INTEGER PRIMARY KEY,
                  SessionId BLOB NOT NULL,
                  RaceId BLOB NULL,
                  TimerId BLOB NOT NULL,
                  Lane INTEGER NOT NULL,
                  Verdict INTEGER NOT NULL,
                  Peak INTEGER NOT NULL,
                  Floor INTEGER NOT NULL,
                  Typical INTEGER NOT NULL,
                  DurationTicks INTEGER NOT NULL,
                  ClockEpoch INTEGER NULL,
                  HardwareTime INTEGER NULL,
                  UtcTicks INTEGER NOT NULL
              );
              CREATE INDEX IF NOT EXISTS IX_DetectionPeaks_RaceId_UtcTicks ON DetectionPeaks (RaceId, UtcTicks);
              CREATE INDEX IF NOT EXISTS IX_DetectionPeaks_SessionId_Lane_UtcTicks ON DetectionPeaks (SessionId, Lane, UtcTicks);
              CREATE TABLE IF NOT EXISTS Settings (
                  Key TEXT PRIMARY KEY,
                  Value TEXT NOT NULL
              );";
        command.ExecuteNonQuery();
    }

    // The tables kept alongside the readings, scoped the same way: by session, and by race or the open practice buffer.
    private static readonly string[] _tables = ["RssiReadings", "DetectionLevels", "DetectionPeaks"];

    /// <summary>Stores the detection levels in a single transaction.</summary>
    public void AddDetection(IReadOnlyList<RecordedDetection> levels)
    {
        if (levels.Count == 0)
        {
            return;
        }

        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            @"INSERT INTO DetectionLevels (SessionId, RaceId, TimerId, Lane, Activity, Flags, Empty, Floor, Noise, Movement, Typical, Entry, Exit, Peak, ClockEpoch, HardwareTime, UtcTicks)
              VALUES ($sessionId, $raceId, $timerId, $lane, $activity, $flags, $empty, $floor, $noise, $movement, $typical, $entry, $exit, $peak, $clockEpoch, $hardwareTime, $utcTicks);";
        SqliteParameter sessionId = command.Parameters.Add("$sessionId", SqliteType.Blob);
        SqliteParameter raceId = command.Parameters.Add("$raceId", SqliteType.Blob);
        SqliteParameter timerId = command.Parameters.Add("$timerId", SqliteType.Blob);
        SqliteParameter lane = command.Parameters.Add("$lane", SqliteType.Integer);
        SqliteParameter activity = command.Parameters.Add("$activity", SqliteType.Integer);
        SqliteParameter flags = command.Parameters.Add("$flags", SqliteType.Integer);
        SqliteParameter empty = command.Parameters.Add("$empty", SqliteType.Integer);
        SqliteParameter floor = command.Parameters.Add("$floor", SqliteType.Integer);
        SqliteParameter noise = command.Parameters.Add("$noise", SqliteType.Integer);
        SqliteParameter movement = command.Parameters.Add("$movement", SqliteType.Integer);
        SqliteParameter typical = command.Parameters.Add("$typical", SqliteType.Integer);
        SqliteParameter entry = command.Parameters.Add("$entry", SqliteType.Integer);
        SqliteParameter exit = command.Parameters.Add("$exit", SqliteType.Integer);
        SqliteParameter peak = command.Parameters.Add("$peak", SqliteType.Integer);
        SqliteParameter clockEpoch = command.Parameters.Add("$clockEpoch", SqliteType.Integer);
        SqliteParameter hardwareTime = command.Parameters.Add("$hardwareTime", SqliteType.Integer);
        SqliteParameter utcTicks = command.Parameters.Add("$utcTicks", SqliteType.Integer);
        command.Prepare();

        foreach (RecordedDetection level in levels)
        {
            LaneDetectionState value = level.Value;
            sessionId.Value = level.SessionId;
            raceId.Value = level.RaceId.HasValue ? level.RaceId.Value : DBNull.Value;
            timerId.Value = value.TimerId;
            lane.Value = value.Lane;
            activity.Value = (int)value.Activity;
            flags.Value = (value.IsLearning ? 1 : 0) | (value.IsManual ? 2 : 0) | (value.IsTesting ? 4 : 0);
            empty.Value = value.Empty;
            floor.Value = value.Floor;
            noise.Value = value.Noise;
            movement.Value = value.Movement;
            typical.Value = value.Typical;
            entry.Value = value.Entry;
            exit.Value = value.Exit;
            peak.Value = value.Peak;
            clockEpoch.Value = value.ClockEpoch.HasValue ? (long)value.ClockEpoch.Value : DBNull.Value;
            hardwareTime.Value = value.HardwareTime.HasValue ? unchecked((long)value.HardwareTime.Value) : DBNull.Value;
            utcTicks.Value = ToUtcTicks(value.UtcTime);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>Stores the peaks in a single transaction.</summary>
    public void AddPeaks(IReadOnlyList<RecordedPeak> peaks)
    {
        if (peaks.Count == 0)
        {
            return;
        }

        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            @"INSERT INTO DetectionPeaks (SessionId, RaceId, TimerId, Lane, Verdict, Peak, Floor, Typical, DurationTicks, ClockEpoch, HardwareTime, UtcTicks)
              VALUES ($sessionId, $raceId, $timerId, $lane, $verdict, $peak, $floor, $typical, $durationTicks, $clockEpoch, $hardwareTime, $utcTicks);";
        SqliteParameter sessionId = command.Parameters.Add("$sessionId", SqliteType.Blob);
        SqliteParameter raceId = command.Parameters.Add("$raceId", SqliteType.Blob);
        SqliteParameter timerId = command.Parameters.Add("$timerId", SqliteType.Blob);
        SqliteParameter lane = command.Parameters.Add("$lane", SqliteType.Integer);
        SqliteParameter verdict = command.Parameters.Add("$verdict", SqliteType.Integer);
        SqliteParameter peak = command.Parameters.Add("$peak", SqliteType.Integer);
        SqliteParameter floor = command.Parameters.Add("$floor", SqliteType.Integer);
        SqliteParameter typical = command.Parameters.Add("$typical", SqliteType.Integer);
        SqliteParameter durationTicks = command.Parameters.Add("$durationTicks", SqliteType.Integer);
        SqliteParameter clockEpoch = command.Parameters.Add("$clockEpoch", SqliteType.Integer);
        SqliteParameter hardwareTime = command.Parameters.Add("$hardwareTime", SqliteType.Integer);
        SqliteParameter utcTicks = command.Parameters.Add("$utcTicks", SqliteType.Integer);
        command.Prepare();

        foreach (RecordedPeak recorded in peaks)
        {
            LanePeak value = recorded.Value;
            sessionId.Value = recorded.SessionId;
            raceId.Value = recorded.RaceId.HasValue ? recorded.RaceId.Value : DBNull.Value;
            timerId.Value = value.TimerId;
            lane.Value = value.Lane;
            verdict.Value = (int)value.Verdict;
            peak.Value = value.Peak;
            floor.Value = value.Floor;
            typical.Value = value.Typical;
            durationTicks.Value = value.Duration.Ticks;
            clockEpoch.Value = value.ClockEpoch.HasValue ? (long)value.ClockEpoch.Value : DBNull.Value;
            hardwareTime.Value = value.HardwareTime.HasValue ? unchecked((long)value.HardwareTime.Value) : DBNull.Value;
            utcTicks.Value = ToUtcTicks(value.PassUtcTime);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// The pass detection levels and peaks stored for the session's lane, from any of its timers, from <paramref name="fromUtcTime"/>
    /// to <paramref name="toUtcTime"/>, in time order.
    /// </summary>
    public LaneDetectionHistory GetSessionLaneDetection(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime)
    {
        using SqliteConnection connection = Open();

        List<QueryModels.LaneDetectionStatus> levels = new();
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.CommandText =
                @"SELECT TimerId, Lane, Activity, Flags, Empty, Floor, Noise, Movement, Typical, Entry, Exit, Peak, ClockEpoch, HardwareTime, UtcTicks
                  FROM DetectionLevels
                  WHERE SessionId = $sessionId AND Lane = $lane AND UtcTicks >= $fromTicks AND UtcTicks <= $toTicks
                  ORDER BY UtcTicks, Id;";
            AddRangeParameters(command, sessionId, lane, fromUtcTime, toUtcTime);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                long flags = reader.GetInt64(3);
                levels.Add(new QueryModels.LaneDetectionStatus(
                    reader.GetGuid(0),
                    (byte)reader.GetInt64(1),
                    (QueryModels.LaneActivity)reader.GetInt64(2),
                    IsLearning: (flags & 1) != 0,
                    IsManual: (flags & 2) != 0,
                    IsTesting: (flags & 4) != 0,
                    (ushort)reader.GetInt64(4),
                    (ushort)reader.GetInt64(5),
                    (ushort)reader.GetInt64(6),
                    (ushort)reader.GetInt64(7),
                    (ushort)reader.GetInt64(8),
                    (ushort)reader.GetInt64(9),
                    (ushort)reader.GetInt64(10),
                    (ushort)reader.GetInt64(11),
                    reader.IsDBNull(13) ? null : unchecked((ulong)reader.GetInt64(13)),
                    reader.IsDBNull(12) ? null : (uint)reader.GetInt64(12),
                    FromUtcTicks(reader.GetInt64(14))));
            }
        }

        List<QueryModels.LanePeakDetected> peaks = new();
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.CommandText =
                @"SELECT TimerId, Lane, Verdict, Peak, Floor, Typical, DurationTicks, ClockEpoch, HardwareTime, UtcTicks
                  FROM DetectionPeaks
                  WHERE SessionId = $sessionId AND Lane = $lane AND UtcTicks >= $fromTicks AND UtcTicks <= $toTicks
                  ORDER BY UtcTicks, Id;";
            AddRangeParameters(command, sessionId, lane, fromUtcTime, toUtcTime);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                peaks.Add(new QueryModels.LanePeakDetected(
                    reader.GetGuid(0),
                    (byte)reader.GetInt64(1),
                    (QueryModels.LanePeakVerdict)reader.GetInt64(2),
                    FromUtcTicks(reader.GetInt64(9)),
                    TimeSpan.FromTicks(reader.GetInt64(6)),
                    (ushort)reader.GetInt64(3),
                    (ushort)reader.GetInt64(4),
                    (ushort)reader.GetInt64(5),
                    reader.IsDBNull(8) ? null : unchecked((ulong)reader.GetInt64(8)),
                    reader.IsDBNull(7) ? null : (uint)reader.GetInt64(7)));
            }
        }

        return new LaneDetectionHistory(levels, peaks);
    }

    private static void AddRangeParameters(SqliteCommand command, Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime)
    {
        command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;
        command.Parameters.Add("$lane", SqliteType.Integer).Value = lane;
        command.Parameters.AddWithValue("$fromTicks", ToUtcTicks(fromUtcTime));
        command.Parameters.AddWithValue("$toTicks", ToUtcTicks(toUtcTime));
    }

    /// <summary>
    /// Stores the readings in a single transaction.
    /// </summary>
    public void Add(IReadOnlyList<RecordedRssi> readings)
    {
        if (readings.Count == 0)
        {
            return;
        }

        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            @"INSERT INTO RssiReadings (SessionId, RaceId, TimerId, Lane, Rssi, ClockEpoch, HardwareTime, UtcTicks)
              VALUES ($sessionId, $raceId, $timerId, $lane, $rssi, $clockEpoch, $hardwareTime, $utcTicks);";
        SqliteParameter sessionId = command.Parameters.Add("$sessionId", SqliteType.Blob);
        SqliteParameter raceId = command.Parameters.Add("$raceId", SqliteType.Blob);
        SqliteParameter timerId = command.Parameters.Add("$timerId", SqliteType.Blob);
        SqliteParameter lane = command.Parameters.Add("$lane", SqliteType.Integer);
        SqliteParameter rssi = command.Parameters.Add("$rssi", SqliteType.Real);
        SqliteParameter clockEpoch = command.Parameters.Add("$clockEpoch", SqliteType.Integer);
        SqliteParameter hardwareTime = command.Parameters.Add("$hardwareTime", SqliteType.Integer);
        SqliteParameter utcTicks = command.Parameters.Add("$utcTicks", SqliteType.Integer);
        command.Prepare();

        foreach (RecordedRssi reading in readings)
        {
            sessionId.Value = reading.SessionId;
            raceId.Value = reading.RaceId.HasValue ? reading.RaceId.Value : DBNull.Value;
            timerId.Value = reading.Value.TimerId;
            lane.Value = reading.Value.Lane;
            rssi.Value = reading.Value.Rssi;
            clockEpoch.Value = reading.Value.ClockEpoch.HasValue ? (long)reading.Value.ClockEpoch.Value : DBNull.Value;
            hardwareTime.Value = reading.Value.HardwareTime.HasValue ? unchecked((long)reading.Value.HardwareTime.Value) : DBNull.Value;
            utcTicks.Value = ToUtcTicks(reading.Value.UtcTime);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// Deletes the open practice readings (those not part of a race) taken before <paramref name="utcTime"/>.
    /// </summary>
    public int DeleteBufferedBefore(DateTime utcTime)
    {
        using SqliteConnection connection = Open();
        int deleted = 0;
        foreach (string table in _tables)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM {table} WHERE RaceId IS NULL AND UtcTicks < $utcTicks;";
            command.Parameters.AddWithValue("$utcTicks", ToUtcTicks(utcTime));
            int count = command.ExecuteNonQuery();
            if (table == "RssiReadings")
            {
                deleted = count;
            }
        }
        return deleted;
    }

    /// <summary>
    /// Moves the session's open practice readings from the given timers and lanes taken from <paramref name="fromUtcTime"/> into the race,
    /// so they're kept with it. Used when a race is picked up after it began, such as after a restart.
    /// </summary>
    public int AssignBufferedToRace(Guid sessionId, Guid raceId, IReadOnlyCollection<Guid> timerIds, IReadOnlyCollection<byte> lanes, DateTime fromUtcTime)
    {
        if (timerIds.Count == 0 || lanes.Count == 0)
        {
            return 0;
        }

        using SqliteConnection connection = Open();
        int moved = 0;
        foreach (string table in _tables)
        {
            using SqliteCommand command = connection.CreateCommand();
            List<string> timerParameters = new();
            foreach ((Guid timerId, int index) in timerIds.Select((x, i) => (x, i)))
            {
                string name = $"$timer{index}";
                command.Parameters.Add(name, SqliteType.Blob).Value = timerId;
                timerParameters.Add(name);
            }
            List<string> laneParameters = new();
            foreach ((byte lane, int index) in lanes.Select((x, i) => (x, i)))
            {
                string name = $"$lane{index}";
                command.Parameters.Add(name, SqliteType.Integer).Value = lane;
                laneParameters.Add(name);
            }
            command.CommandText =
                $@"UPDATE {table} SET RaceId = $raceId
                   WHERE SessionId = $sessionId AND RaceId IS NULL AND UtcTicks >= $utcTicks
                   AND TimerId IN ({string.Join(", ", timerParameters)}) AND Lane IN ({string.Join(", ", laneParameters)});";
            command.Parameters.Add("$raceId", SqliteType.Blob).Value = raceId;
            command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;
            command.Parameters.AddWithValue("$utcTicks", ToUtcTicks(fromUtcTime));
            int count = command.ExecuteNonQuery();
            if (table == "RssiReadings")
            {
                moved = count;
            }
        }
        return moved;
    }

    public int DeleteRace(Guid raceId)
    {
        using SqliteConnection connection = Open();
        int deleted = 0;
        foreach (string table in _tables)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM {table} WHERE RaceId = $raceId;";
            command.Parameters.Add("$raceId", SqliteType.Blob).Value = raceId;
            int count = command.ExecuteNonQuery();
            if (table == "RssiReadings")
            {
                deleted = count;
            }
        }

        // Races are deleted to free up space, so hand the freed pages back rather than keep them for later readings.
        Vacuum(connection);
        return deleted;
    }

    /// <summary>Hands the database's free pages back to the file system, shrinking the file.</summary>
    public void Vacuum()
    {
        using SqliteConnection connection = Open();
        Vacuum(connection);
    }

    private static void Vacuum(SqliteConnection connection)
    {
        using SqliteCommand vacuum = connection.CreateCommand();
        vacuum.CommandText = "PRAGMA incremental_vacuum;";
        vacuum.ExecuteNonQuery();
    }

    private const string _practiceBufferLengthKey = "PracticeBufferLengthSeconds";

    /// <summary>The stored length of the open practice buffer, or null if it's never been set.</summary>
    public TimeSpan? GetPracticeBufferLength()
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Key = $key;";
        command.Parameters.AddWithValue("$key", _practiceBufferLengthKey);
        return command.ExecuteScalar() is string value && long.TryParse(value, CultureInfo.InvariantCulture, out long seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    public void SetPracticeBufferLength(TimeSpan length)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Settings (Key, Value) VALUES ($key, $value) ON CONFLICT (Key) DO UPDATE SET Value = excluded.Value;";
        command.Parameters.AddWithValue("$key", _practiceBufferLengthKey);
        command.Parameters.AddWithValue("$value", ((long)length.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    /// <summary>The size of the database on disk, including its write-ahead log.</summary>
    public long GetDatabaseSizeBytes()
    {
        long size = 0;
        foreach (string file in new[] { _databaseFile, _databaseFile + "-wal" })
        {
            FileInfo info = new(file);
            if (info.Exists)
            {
                size += info.Length;
            }
        }
        return size;
    }

    public IReadOnlyList<RaceRssiSummary> GetSessionRaceSummaries(Guid sessionId)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            @"SELECT RaceId, COUNT(*), MIN(UtcTicks), MAX(UtcTicks)
              FROM RssiReadings
              WHERE SessionId = $sessionId AND RaceId IS NOT NULL
              GROUP BY RaceId;";
        command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;

        List<RaceRssiSummary> summaries = new();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            summaries.Add(new RaceRssiSummary(reader.GetGuid(0), reader.GetInt64(1), FromUtcTicks(reader.GetInt64(2)), FromUtcTicks(reader.GetInt64(3))));
        }
        return summaries;
    }

    public IReadOnlyList<QueryRssiValue> GetRaceReadings(Guid raceId, byte? lane)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            @"SELECT TimerId, Lane, Rssi, ClockEpoch, HardwareTime, UtcTicks
              FROM RssiReadings
              WHERE RaceId = $raceId AND ($lane IS NULL OR Lane = $lane)
              ORDER BY UtcTicks, Id;";
        command.Parameters.Add("$raceId", SqliteType.Blob).Value = raceId;
        command.Parameters.Add("$lane", SqliteType.Integer).Value = lane.HasValue ? lane.Value : DBNull.Value;
        return ReadValues(command);
    }

    public IReadOnlyList<RssiPeriod> GetSessionLanePeriods(Guid sessionId, byte lane)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            @"SELECT RaceId, COUNT(*), MIN(UtcTicks), MAX(UtcTicks)
              FROM RssiReadings
              WHERE SessionId = $sessionId AND Lane = $lane
              GROUP BY RaceId;";
        command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;
        command.Parameters.Add("$lane", SqliteType.Integer).Value = lane;

        List<RssiPeriod> periods = new();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            periods.Add(new RssiPeriod(reader.IsDBNull(0) ? null : reader.GetGuid(0), reader.GetInt64(1), FromUtcTicks(reader.GetInt64(2)), FromUtcTicks(reader.GetInt64(3))));
        }
        return periods;
    }

    public IReadOnlyList<QueryRssiValue> GetSessionLaneReadings(Guid sessionId, byte lane, DateTime fromUtcTime, DateTime toUtcTime)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            @"SELECT TimerId, Lane, Rssi, ClockEpoch, HardwareTime, UtcTicks
              FROM RssiReadings
              WHERE SessionId = $sessionId AND Lane = $lane AND UtcTicks >= $fromTicks AND UtcTicks <= $toTicks
              ORDER BY UtcTicks, Id;";
        command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;
        command.Parameters.Add("$lane", SqliteType.Integer).Value = lane;
        command.Parameters.AddWithValue("$fromTicks", ToUtcTicks(fromUtcTime));
        command.Parameters.AddWithValue("$toTicks", ToUtcTicks(toUtcTime));
        return ReadValues(command);
    }

    private static List<QueryRssiValue> ReadValues(SqliteCommand command)
    {
        List<QueryRssiValue> values = new();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            values.Add(new QueryRssiValue(
                reader.GetGuid(0),
                (byte)reader.GetInt64(1),
                (float)reader.GetDouble(2),
                reader.IsDBNull(4) ? null : unchecked((ulong)reader.GetInt64(4)),
                reader.IsDBNull(3) ? null : (uint)reader.GetInt64(3),
                FromUtcTicks(reader.GetInt64(5))));
        }
        return values;
    }

    private SqliteConnection Open()
    {
        SqliteConnection connection = new(_connectionString);
        connection.Open();
        return connection;
    }

    private static long ToUtcTicks(DateTime time) => (time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time).Ticks;
    private static DateTime FromUtcTicks(long ticks) => new(ticks, DateTimeKind.Utc);
}
