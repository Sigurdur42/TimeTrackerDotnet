using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TimeTracker.Models;

namespace TimeTracker.Controller;

/// <summary>
///     A clock in/out record of the TimeTrack Python app (table <c>records</c>, kind <c>clock</c>)
/// </summary>
public record TimeTrackRecord(string Uuid, DateTime Start, DateTime End, int Pause, string Tags);

/// <summary>
///     Outcome of an export, or of a dry run when nothing was written
/// </summary>
public class TimeTrackExportResult
{
    public string DatabaseFile { get; init; } = "";
    public bool IsDryRun { get; init; }
    public List<DateOnly> ExportedDays { get; } = [];

    public int Added { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }

    /// <summary>
    ///     Records of an earlier export that are no longer part of the export, e.g. travel that was removed: removed if
    ///     never synced, otherwise marked deleted, which deletes them in TimeTrack at the next sync
    /// </summary>
    public int Removed { get; set; }

    public string Summary
    {
        get
        {
            var lines = new List<string>
            {
                IsDryRun ? $"Days to export: {ExportedDays.Count}" : $"Days exported: {ExportedDays.Count}",
                $"Records new: {Added}, changed: {Updated}, unchanged: {Unchanged}"
            };
            if (Removed > 0) lines.Add($"Records of an earlier export removed: {Removed} (deleted in TimeTrack at the next sync)");
            lines.Add("Other records in TimeTrack are not changed.");
            lines.Add($"Database: {DatabaseFile}");
            return string.Join(Environment.NewLine, lines);
        }
    }
}

/// <summary>
///     Writes the days of the Excel view into the offline store of the TimeTrack Python app (timetracker.db), from where
///     that app syncs them to TimeTrack. Only records created by the export are changed: the store contains records of
///     other users as well, and it does not tell whose a record is.
/// </summary>
public class TimeTrackExporter
{
    /// <summary>
    ///     First day to be exported
    /// </summary>
    public static readonly DateOnly FirstDay = new(2026, 12, 1);

    public const string PassiveTravelTag = "Passive Reisezeit (Reiner Reisetag)";
    public const string PassiveTravelWithWorkTag = "Passive Reisezeit (Mix Arbeitszeit + Reisezeit)";

    private const string DefaultTimeZone = "Europe/Berlin";

    public TimeTrackExporter(string databaseFile, string timeZoneId = DefaultTimeZone)
    {
        DatabaseFile = databaseFile;
        TimeZoneId = timeZoneId;
        TimeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
    }

    public string DatabaseFile { get; }
    public string TimeZoneId { get; }
    public TimeZoneInfo TimeZone { get; }

    /// <summary>
    ///     The exporter for the store of the Python app: <c>TIMETRACKER_DB</c> or ~/.local/share/timetracker/timetracker.db
    ///     and the zone <c>TIMETRACKER_TZ</c> or Europe/Berlin, as used by the Python app
    /// </summary>
    public static TimeTrackExporter CreateDefault()
    {
        var file = Environment.GetEnvironmentVariable("TIMETRACKER_DB");
        if (string.IsNullOrWhiteSpace(file))
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "timetracker", "timetracker.db");
        else if (file.StartsWith('~'))
            file = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + file[1..];

        var zone = Environment.GetEnvironmentVariable("TIMETRACKER_TZ");
        return new TimeTrackExporter(file, string.IsNullOrWhiteSpace(zone) || !zone.Contains('/') ? DefaultTimeZone : zone);
    }

    /// <summary>
    ///     The clock records of a day of the Excel view, one for each of its blocks. The work contains the break of the
    ///     Excel view, passive travel is tagged as travel day if there is neither work nor active travel.
    /// </summary>
    public static List<TimeTrackRecord> CreateRecords(TimeRecordExcel day)
    {
        var passiveTags = day.Segments.Any(_ => _.Kind != TimeSegmentKind.TravelPassive) ? PassiveTravelWithWorkTag : PassiveTravelTag;
        return day.Segments
            .Select(_ => new TimeTrackRecord(CreateUuid(day.Date, _.Name), _.Start, _.End,
                _.Kind == TimeSegmentKind.Work ? day.BreakMinutes : 0,
                _.Kind == TimeSegmentKind.TravelPassive ? passiveTags : ""))
            .OrderBy(_ => _.Start)
            .ToList();
    }

    /// <summary>
    ///     A UUID that is the same for the same record of a day, so a repeated export updates its records
    /// </summary>
    public static string CreateUuid(DateOnly date, string kind)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"TimeTrackerDotnet:{date:yyyy-MM-dd}:{kind}"));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30); // version 3 (name based, MD5)
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // RFC 4122 variant
        var hex = Convert.ToHexStringLower(hash);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    /// <summary>
    ///     Exports the days since <see cref="FirstDay" />. With <paramref name="dryRun" /> nothing is written, the result
    ///     tells what would be done.
    /// </summary>
    public TimeTrackExportResult Export(IEnumerable<TimeRecordExcel> days, bool dryRun = false)
    {
        if (!File.Exists(DatabaseFile))
            throw new FileNotFoundException($"The database of TimeTrack was not found: {DatabaseFile}. Start the TimeTrack app once to create it.", DatabaseFile);

        var result = new TimeTrackExportResult { DatabaseFile = DatabaseFile, IsDryRun = dryRun };
        var exported = days
            .Where(_ => _.Date >= FirstDay)
            .OrderBy(_ => _.Date)
            .Select(_ => (Day: _, Records: CreateRecords(_)))
            .Where(_ => _.Records.Count > 0)
            .ToList();
        var exportedUuids = exported.SelectMany(_ => _.Records).Select(_ => _.Uuid).ToHashSet();

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabaseFile,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 10
        }.ToString());
        connection.Open();
        using var transaction = connection.BeginTransaction();

        // Records of earlier exports are recognized by their UUID, see CreateUuid
        var stored = ReadSince(connection, transaction, FirstDay.AddDays(-1), exportedUuids);
        var own = stored
            .Where(_ => exportedUuids.Contains(_.Uuid) || IsOwnUuid(_.Uuid, ParseDate(_.Start)))
            .ToDictionary(_ => _.Uuid);

        var now = Format(DateTime.Now);
        foreach (var (day, records) in exported)
        {
            result.ExportedDays.Add(day.Date);
            foreach (var record in records)
            {
                if (!own.TryGetValue(record.Uuid, out var row))
                {
                    Insert(connection, transaction, record, now);
                    result.Added++;
                }
                else if (UpdateIfChanged(connection, transaction, row, record, now))
                {
                    result.Updated++;
                }
                else
                {
                    result.Unchanged++;
                }
            }
        }

        // Records of earlier exports that are no longer exported, deleted like in the Python app
        foreach (var row in own.Values.Where(_ => !exportedUuids.Contains(_.Uuid) && _.State != "deleted" && ParseDate(_.Start) >= FirstDay.AddDays(-1)))
        {
            Execute(connection, transaction, row.State == "new"
                ? "DELETE FROM records WHERE uuid = $uuid"
                : "UPDATE records SET state = 'deleted', updated_at = $now WHERE uuid = $uuid", ("$uuid", row.Uuid), ("$now", now));
            result.Removed++;
        }

        if (dryRun) transaction.Rollback();
        else transaction.Commit();

        return result;
    }

    private sealed record StoredRecord(string Uuid, string Start, string? End, int Pause, string Notes, string Tags, string State, long? RemoteId);

    /// <summary>
    ///     The clock records starting on or after the given day and the records with the given UUIDs. The start is stored
    ///     in local time with offset, so its first 10 characters are the local date.
    /// </summary>
    private static List<StoredRecord> ReadSince(SqliteConnection connection, SqliteTransaction transaction, DateOnly date, IEnumerable<string> uuids)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT uuid, start, end, pause, notes, tags, state, remote_id FROM records" +
                              " WHERE (kind = 'clock' AND substr(start, 1, 10) >= $date) OR uuid IN (SELECT value FROM json_each($uuids))";
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$uuids", JsonSerializer.Serialize(uuids));

        var result = new List<StoredRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(new StoredRecord(
                reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetInt32(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetInt64(7)));

        return result;
    }

    private static DateOnly ParseDate(string start)
    {
        return DateOnly.ParseExact(start[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Kinds of records of a day, part of their UUID
    /// </summary>
    private static readonly string[] RecordKinds =
    [
        "work",
        .. from kind in new[] { "active", "passive" }
        from position in new[] { "", "-before", "-after" }
        from number in Enumerable.Range(1, 5)
        select kind + position + (number > 1 ? $"-{number}" : "")
    ];

    /// <summary>
    ///     True if the UUID was created by the export for a record starting on the given day. Travel before the work may
    ///     start on the day before the exported day. Further blocks of the same kind are numbered, up to 5 are recognized.
    /// </summary>
    public static bool IsOwnUuid(string uuid, DateOnly startDate)
    {
        return RecordKinds.Any(kind => CreateUuid(startDate, kind) == uuid || CreateUuid(startDate.AddDays(1), kind) == uuid);
    }

    private void Insert(SqliteConnection connection, SqliteTransaction transaction, TimeTrackRecord record, string now)
    {
        Execute(connection, transaction,
            "INSERT INTO records (uuid, kind, start, end, pause, notes, tags, tz, state, created_at, updated_at)" +
            " VALUES ($uuid, 'clock', $start, $end, $pause, '', $tags, $tz, 'new', $now, $now)",
            ("$uuid", record.Uuid), ("$start", Format(record.Start)), ("$end", Format(record.End)),
            ("$pause", record.Pause), ("$tags", record.Tags), ("$tz", TimeZoneId), ("$now", now));
    }

    /// <summary>
    ///     Updates a record of an earlier export. A synced record becomes dirty, a deleted one is restored.
    /// </summary>
    private bool UpdateIfChanged(SqliteConnection connection, SqliteTransaction transaction, StoredRecord row, TimeTrackRecord record, string now)
    {
        var start = Format(record.Start);
        var end = Format(record.End);
        if (row.Start == start && row.End == end && row.Pause == record.Pause && row.Tags == record.Tags && row.State != "deleted") return false;

        var state = row.State switch
        {
            "synced" => "dirty",
            "deleted" => row.RemoteId is null ? "new" : "dirty",
            _ => row.State
        };
        Execute(connection, transaction,
            "UPDATE records SET start = $start, end = $end, pause = $pause, tags = $tags, state = $state, updated_at = $now WHERE uuid = $uuid",
            ("$uuid", row.Uuid), ("$start", start), ("$end", end), ("$pause", record.Pause), ("$tags", record.Tags), ("$state", state), ("$now", now));
        return true;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    ///     ISO 8601 with the offset of the zone, as written by the Python app, e.g. 2026-12-07T08:00:00+01:00
    /// </summary>
    private string Format(DateTime localTime)
    {
        var unspecified = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        var offset = TimeZone.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }
}
