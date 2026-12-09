using Microsoft.Data.Sqlite;
using NaeTime.Hardware;
using QueryRssiValue = NaeTime.Query.Abstractions.Models.RssiValue;
using RaceRssiSummary = NaeTime.Query.Abstractions.Models.RaceRssiSummary;
using RssiPeriod = NaeTime.Query.Abstractions.Models.RssiPeriod;

namespace NaeTime.Client.BlazorWebApp.Rssi;

/// <summary>
/// An RSSI reading to store. Readings with a <paramref name="RaceId"/> are kept until the race's readings are deleted; the rest
/// are the session's rolling open practice buffer.
/// </summary>
internal readonly record struct RecordedRssi(Guid SessionId, Guid? RaceId, RssiValue Value);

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
              CREATE INDEX IF NOT EXISTS IX_RssiReadings_SessionId_Lane_UtcTicks ON RssiReadings (SessionId, Lane, UtcTicks);";
        command.ExecuteNonQuery();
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
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM RssiReadings WHERE RaceId IS NULL AND UtcTicks < $utcTicks;";
        command.Parameters.AddWithValue("$utcTicks", ToUtcTicks(utcTime));
        return command.ExecuteNonQuery();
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
            $@"UPDATE RssiReadings SET RaceId = $raceId
               WHERE SessionId = $sessionId AND RaceId IS NULL AND UtcTicks >= $utcTicks
               AND TimerId IN ({string.Join(", ", timerParameters)}) AND Lane IN ({string.Join(", ", laneParameters)});";
        command.Parameters.Add("$raceId", SqliteType.Blob).Value = raceId;
        command.Parameters.Add("$sessionId", SqliteType.Blob).Value = sessionId;
        command.Parameters.AddWithValue("$utcTicks", ToUtcTicks(fromUtcTime));
        return command.ExecuteNonQuery();
    }

    public int DeleteRace(Guid raceId)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM RssiReadings WHERE RaceId = $raceId;";
        command.Parameters.Add("$raceId", SqliteType.Blob).Value = raceId;
        int deleted = command.ExecuteNonQuery();

        // Races are deleted to free up space, so hand the freed pages back rather than keep them for later readings.
        using SqliteCommand vacuum = connection.CreateCommand();
        vacuum.CommandText = "PRAGMA incremental_vacuum;";
        vacuum.ExecuteNonQuery();
        return deleted;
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
