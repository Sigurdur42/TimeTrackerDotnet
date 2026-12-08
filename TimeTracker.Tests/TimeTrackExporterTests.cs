using Microsoft.Data.Sqlite;
using TimeTracker.Controller;
using TimeTracker.Models;
using TimeTracker.ViewModels;

namespace TimeTracker.Tests;

public class TimeTrackExporterTests
{
    // Table "records" as created by the TimeTrack Python app (timetracker/store.py)
    private const string Schema = """
                                  CREATE TABLE IF NOT EXISTS records (
                                    uuid       TEXT PRIMARY KEY,
                                    kind       TEXT NOT NULL CHECK (kind IN ('clock', 'entry')),
                                    start      TEXT NOT NULL,
                                    end        TEXT,
                                    pause      INTEGER NOT NULL DEFAULT 0,
                                    notes      TEXT NOT NULL DEFAULT '',
                                    tags       TEXT NOT NULL DEFAULT '',
                                    client     TEXT,
                                    project    TEXT,
                                    task       TEXT,
                                    tz         TEXT NOT NULL,
                                    remote_id  INTEGER,
                                    state      TEXT NOT NULL DEFAULT 'new'
                                               CHECK (state IN ('new', 'dirty', 'deleted', 'synced')),
                                    last_error TEXT,
                                    created_at TEXT NOT NULL,
                                    updated_at TEXT NOT NULL
                                  );
                                  """;

    private string _tempDirectory = null!;
    private string _databaseFile = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TimeTrackExporterTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _databaseFile = Path.Combine(_tempDirectory, "timetracker.db");
        Execute(Schema);
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_tempDirectory, true);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databaseFile};Pooling=False");
        connection.Open();
        return connection;
    }

    private void Execute(string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void AddExisting(string uuid, string start, string? end, string state, string kind = "clock", long? remoteId = 1)
    {
        Execute($"INSERT INTO records (uuid, kind, start, end, tz, state, remote_id, created_at, updated_at) VALUES " +
                $"('{uuid}', '{kind}', '{start}', {(end is null ? "NULL" : $"'{end}'")}, 'Europe/Berlin', '{state}', {(remoteId?.ToString() ?? "NULL")}, 'x', 'x')");
    }

    private record Row(string Uuid, string Kind, string Start, string? End, long Pause, string Tags, string Tz, string State);

    private List<Row> Rows()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT uuid, kind, start, end, pause, tags, tz, state FROM records ORDER BY start";
        using var reader = command.ExecuteReader();
        var result = new List<Row>();
        while (reader.Read())
            result.Add(new Row(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt64(4), reader.GetString(5), reader.GetString(6), reader.GetString(7)));
        return result;
    }

    private static TimeOnly T(string time) => TimeOnly.Parse(time);

    private static DateTime At(DateOnly date, string time) => date.ToDateTime(T(time));

    private static TimeRecordExcel Work(DateOnly date, string start, string end, int breakMinutes = 45)
    {
        var from = At(date, start);
        var to = At(date, end);
        if (to <= from) to = to.AddDays(1);
        return new TimeRecordExcel { Date = date, BreakMinutes = breakMinutes, Segments = [new TimeSegment(TimeSegmentKind.Work, from, to, "work")] };
    }

    private TimeTrackExporter Target => new(_databaseFile);

    private static readonly DateOnly Monday = new(2026, 12, 7);

    #region CreateRecords

    [Test]
    public void WorkIsOneRecordWithTheBreakOfTheExcelView()
    {
        var records = TimeTrackExporter.CreateRecords(Work(Monday, "08:00", "16:45"));

        Assert.That(records, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(records[0].Start, Is.EqualTo(new DateTime(2026, 12, 7, 8, 0, 0)));
            Assert.That(records[0].End, Is.EqualTo(new DateTime(2026, 12, 7, 16, 45, 0)));
            Assert.That(records[0].Pause, Is.EqualTo(45));
            Assert.That(records[0].Tags, Is.Empty);
        });
    }

    [Test]
    public void TravelIsExportedBeforeAndAfterTheWorkAsRecorded()
    {
        // As calculated by the Excel view: 8 h work, 2 h active travel before, 3 h passive travel after
        var days = new TimeRecordCalculator().CalculateByDay([
            new TimeRecord { Date = Monday, Start = T("08:00"), End = T("16:00") },
            new TimeRecord { Date = Monday, Start = T("06:00"), End = T("08:00"), TravelActive = true },
            new TimeRecord { Date = Monday, Start = T("16:00"), End = T("19:00"), TravelPassive = true }
        ]);
        var excel = new TimeRecordCalculator().CalculateExcel(days).Single();

        var records = TimeTrackExporter.CreateRecords(excel);

        Assert.Multiple(() =>
        {
            Assert.That(records.Select(_ => $"{_.Start:HH:mm}-{_.End:HH:mm}"), Is.EqualTo(new[]
            {
                "06:00-08:00", // active before
                "08:00-16:45", // work with break
                "16:45-19:45" // passive after
            }));
            Assert.That(records.Select(_ => _.Uuid), Is.EqualTo(new[] { "active-before", "work", "passive-after" }.Select(_ => TimeTrackExporter.CreateUuid(Monday, _))));
            for (var i = 1; i < records.Count; i++) Assert.That(records[i].Start, Is.GreaterThanOrEqualTo(records[i - 1].End), "No overlap");
            Assert.That(records.Where(_ => _.Pause == 0 && _.Tags == "").Sum(_ => (_.End - _.Start).TotalHours), Is.EqualTo(2), "Active travel");
            Assert.That(records.Where(_ => _.Tags == TimeTrackExporter.PassiveTravelWithWorkTag).Sum(_ => (_.End - _.Start).TotalHours), Is.EqualTo(3), "Passive travel");
            Assert.That(records.Single(_ => _.Pause == 45).End - records.Single(_ => _.Pause == 45).Start, Is.EqualTo(TimeSpan.FromHours(8.75)), "Work");
        });
    }

    [Test]
    public void PassiveTravelOnlyIsATravelDay()
    {
        var records = TimeTrackExporter.CreateRecords(new TimeRecordExcel
        {
            Date = Monday,
            Segments = [new TimeSegment(TimeSegmentKind.TravelPassive, At(Monday, "08:00"), At(Monday, "14:00"), "passive")]
        });

        Assert.Multiple(() =>
        {
            Assert.That(records.Single().Tags, Is.EqualTo(TimeTrackExporter.PassiveTravelTag));
            Assert.That(records.Single().End - records.Single().Start, Is.EqualTo(TimeSpan.FromHours(6)));
            Assert.That(records.Single().Pause, Is.Zero);
        });
    }

    [Test]
    public void BreakOfTheDayIsExported()
    {
        var record = TimeTrackExporter.CreateRecords(Work(Monday, "08:00", "13:00", 0)).Single();

        Assert.That(record.Pause, Is.Zero);
    }

    [Test]
    public void TravelBeforeMidnightStartsOnTheDayBefore()
    {
        var days = new TimeRecordCalculator().CalculateByDay([
            new TimeRecord { Date = Monday, Start = T("01:00"), End = T("09:00") },
            new TimeRecord { Date = Monday, Start = T("09:00"), End = T("13:00"), TravelPassive = true }
        ]);
        days[0].Travel = [];
        var excel = new TimeRecordCalculator().CalculateExcel(days).Single();

        var first = TimeTrackExporter.CreateRecords(excel).First();

        Assert.Multiple(() =>
        {
            Assert.That(first.Start, Is.EqualTo(new DateTime(2026, 12, 6, 23, 0, 0)), "Half of the travel without times before the work");
            Assert.That(TimeTrackExporter.IsOwnUuid(first.Uuid, new DateOnly(2026, 12, 6)), Is.True);
        });
    }

    [Test]
    public void FurtherTravelOfTheSameKindIsRecognizedAsOwnRecord()
    {
        Assert.That(TimeTrackExporter.IsOwnUuid(TimeTrackExporter.CreateUuid(Monday, "active-before-2"), Monday), Is.True);
    }

    [Test]
    public void WorkOverMidnightEndsOnTheNextDay()
    {
        var record = TimeTrackExporter.CreateRecords(Work(Monday, "20:00", "02:00")).Single();

        Assert.That(record.End, Is.EqualTo(new DateTime(2026, 12, 8, 2, 0, 0)));
    }

    [Test]
    public void UuidIsAStableValidUuid()
    {
        var uuid = TimeTrackExporter.CreateUuid(Monday, "work");

        Assert.Multiple(() =>
        {
            Assert.That(Guid.TryParse(uuid, out _), Is.True);
            Assert.That(uuid[14], Is.EqualTo('3'), "Version 3");
            Assert.That(TimeTrackExporter.CreateUuid(Monday, "work"), Is.EqualTo(uuid));
            Assert.That(TimeTrackExporter.CreateUuid(Monday, "active-before"), Is.Not.EqualTo(uuid));
            Assert.That(TimeTrackExporter.CreateUuid(Monday.AddDays(1), "work"), Is.Not.EqualTo(uuid));
        });
    }

    #endregion

    #region Export

    [Test]
    public void ExportsTheDaysSinceTheFirstDayAsNewClockRecords()
    {
        var result = Target.Export([Work(new DateOnly(2026, 11, 30), "08:00", "16:45"), Work(Monday, "08:00", "16:45")]);

        var row = Rows().Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.Uuid, Is.EqualTo(TimeTrackExporter.CreateUuid(Monday, "work")));
            Assert.That(row.Kind, Is.EqualTo("clock"));
            Assert.That(row.Start, Is.EqualTo("2026-12-07T08:00:00+01:00"));
            Assert.That(row.End, Is.EqualTo("2026-12-07T16:45:00+01:00"));
            Assert.That(row.Pause, Is.EqualTo(45));
            Assert.That(row.Tz, Is.EqualTo("Europe/Berlin"));
            Assert.That(row.State, Is.EqualTo("new"));
            Assert.That(result.ExportedDays, Is.EqualTo(new[] { Monday }));
            Assert.That(result.Added, Is.EqualTo(1));
        });
    }

    [Test]
    public void SummerTimeHasItsOffset()
    {
        var target = new TimeTrackExporter(_databaseFile);
        var records = TimeTrackExporter.CreateRecords(Work(new DateOnly(2027, 7, 5), "08:00", "16:45"));
        target.Export([Work(new DateOnly(2027, 7, 5), "08:00", "16:45")]);

        Assert.Multiple(() =>
        {
            Assert.That(records, Has.Count.EqualTo(1));
            Assert.That(Rows().Single().Start, Is.EqualTo("2027-07-05T08:00:00+02:00"));
        });
    }

    [Test]
    public void OtherRecordsAreNotChanged()
    {
        // The store contains records of other users, e.g. a running clock-in
        AddExisting("synced-same-day", "2026-12-07T07:00:00+01:00", "2026-12-07T15:00:00+01:00", "synced");
        AddExisting("new-same-day", "2026-12-07T16:00:00+01:00", "2026-12-07T17:00:00+01:00", "new", remoteId: null);
        AddExisting("running", "2026-12-07T12:00:00+01:00", null, "synced");
        AddExisting("entry-same-day", "2026-12-07T09:00:00+01:00", "2026-12-07T10:00:00+01:00", "synced", "entry");

        var result = Target.Export([Work(Monday, "08:00", "16:45")]);

        var rows = Rows().ToDictionary(_ => _.Uuid);
        Assert.Multiple(() =>
        {
            Assert.That(rows.Keys, Is.EquivalentTo(new[] { "synced-same-day", "new-same-day", "running", "entry-same-day", TimeTrackExporter.CreateUuid(Monday, "work") }));
            Assert.That(rows["synced-same-day"].State, Is.EqualTo("synced"));
            Assert.That(rows["new-same-day"].State, Is.EqualTo("new"));
            Assert.That(rows["running"].End, Is.Null);
            Assert.That(result.ExportedDays, Is.EqualTo(new[] { Monday }));
            Assert.That(result.Removed, Is.Zero);
            Assert.That(result.Summary, Does.Contain("Other records in TimeTrack are not changed"));
        });
    }

    [Test]
    public void RepeatedExportUpdatesItsRecords()
    {
        Target.Export([Work(Monday, "08:00", "16:45")]);
        var uuid = TimeTrackExporter.CreateUuid(Monday, "work");
        Execute($"UPDATE records SET state = 'synced', remote_id = 7 WHERE uuid = '{uuid}'");

        var unchanged = Target.Export([Work(Monday, "08:00", "16:45")]);
        var stateUnchanged = Rows().Single().State;
        var changed = Target.Export([Work(Monday, "08:00", "17:45")]);

        var row = Rows().Single();
        Assert.Multiple(() =>
        {
            Assert.That(unchanged.Unchanged, Is.EqualTo(1));
            Assert.That(unchanged.Added, Is.Zero);
            Assert.That(stateUnchanged, Is.EqualTo("synced"));
            Assert.That(changed.Updated, Is.EqualTo(1));
            Assert.That(row.End, Is.EqualTo("2026-12-07T17:45:00+01:00"));
            Assert.That(row.State, Is.EqualTo("dirty"), "Sent as update at the next sync");
        });
    }

    [Test]
    public void RecordMovedToAnotherDayIsStillFound()
    {
        Target.Export([Work(Monday, "08:00", "16:45")]);
        var uuid = TimeTrackExporter.CreateUuid(Monday, "work");
        Execute($"UPDATE records SET start = '2026-11-02T08:00:00+01:00', state = 'synced', remote_id = 7 WHERE uuid = '{uuid}'");

        var result = Target.Export([Work(Monday, "08:00", "16:45")]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Updated, Is.EqualTo(1));
            Assert.That(Rows().Single().Start, Is.EqualTo("2026-12-07T08:00:00+01:00"));
        });
    }

    [Test]
    public void RecordsOfAnEarlierExportThatAreNoLongerExportedAreRemoved()
    {
        // First with travel, then the travel was removed and a day deleted in the time tracker
        var travel = new TimeRecordExcel
        {
            Date = Monday,
            BreakMinutes = 45,
            Segments =
            [
                new TimeSegment(TimeSegmentKind.TravelActive, At(Monday, "07:00"), At(Monday, "08:00"), "active-before"),
                new TimeSegment(TimeSegmentKind.Work, At(Monday, "08:00"), At(Monday, "16:45"), "work"),
                new TimeSegment(TimeSegmentKind.TravelActive, At(Monday, "16:45"), At(Monday, "17:45"), "active-after")
            ]
        };
        Target.Export([travel, Work(Monday.AddDays(1), "08:00", "16:45")]);
        Execute($"UPDATE records SET state = 'synced', remote_id = 1 WHERE uuid = '{TimeTrackExporter.CreateUuid(Monday, "active-before")}'");
        AddExisting("other", "2026-12-08T07:00:00+01:00", "2026-12-08T15:00:00+01:00", "synced");

        var result = Target.Export([Work(Monday, "08:00", "16:45")]);

        var states = Rows().ToDictionary(_ => _.Uuid, _ => _.State);
        Assert.Multiple(() =>
        {
            Assert.That(result.Removed, Is.EqualTo(3));
            Assert.That(states[TimeTrackExporter.CreateUuid(Monday, "active-before")], Is.EqualTo("deleted"), "Synced, deleted in TimeTrack at the next sync");
            Assert.That(states.ContainsKey(TimeTrackExporter.CreateUuid(Monday, "active-after")), Is.False, "Never synced, removed");
            Assert.That(states.ContainsKey(TimeTrackExporter.CreateUuid(Monday.AddDays(1), "work")), Is.False);
            Assert.That(states[TimeTrackExporter.CreateUuid(Monday, "work")], Is.EqualTo("new"));
            Assert.That(states["other"], Is.EqualTo("synced"));
        });
    }

    [Test]
    public void DeletedRecordOfAnEarlierExportIsRestored()
    {
        Target.Export([Work(Monday, "08:00", "16:45")]);
        Execute($"UPDATE records SET state = 'deleted', remote_id = 7 WHERE uuid = '{TimeTrackExporter.CreateUuid(Monday, "work")}'");

        var result = Target.Export([Work(Monday, "08:00", "16:45")]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Updated, Is.EqualTo(1));
            Assert.That(Rows().Single().State, Is.EqualTo("dirty"));
        });
    }

    [Test]
    public void DryRunWritesNothing()
    {
        var result = Target.Export([Work(Monday, "08:00", "16:45")], true);

        Assert.Multiple(() =>
        {
            Assert.That(result.Added, Is.EqualTo(1));
            Assert.That(result.Summary, Does.StartWith("Days to export: 1"));
            Assert.That(Rows(), Is.Empty);
        });
    }

    [Test]
    public void MissingDatabaseIsNotCreated()
    {
        var file = Path.Combine(_tempDirectory, "missing.db");

        Assert.Multiple(() =>
        {
            Assert.That(() => new TimeTrackExporter(file).Export([Work(Monday, "08:00", "16:45")]), Throws.TypeOf<FileNotFoundException>());
            Assert.That(File.Exists(file), Is.False);
        });
    }

    #endregion

    #region Dialog

    [Test]
    public void DialogShowsTheDryRunAndExportsOnConfirmation()
    {
        var calls = new List<bool>();
        var target = new ExportTimeTrackViewModel(dryRun =>
        {
            calls.Add(dryRun);
            return new TimeTrackExportResult { IsDryRun = dryRun };
        });
        var before = (target.Summary, target.CanExport, target.IsDone);

        target.Export();
        target.Export();

        Assert.Multiple(() =>
        {
            Assert.That(before.Summary, Does.StartWith("Days to export"));
            Assert.That(before.CanExport, Is.True);
            Assert.That(before.IsDone, Is.False);
            Assert.That(calls, Is.EqualTo(new[] { true, false }), "Exported once");
            Assert.That(target.Summary, Does.StartWith("Days exported"));
            Assert.That(target.IsDone, Is.True);
            Assert.That(target.CanExport, Is.False);
        });
    }

    [Test]
    public void DialogShowsErrors()
    {
        var target = new ExportTimeTrackViewModel(_ => throw new FileNotFoundException("not found"));

        Assert.Multiple(() =>
        {
            Assert.That(target.Error, Does.Contain("not found"));
            Assert.That(target.CanExport, Is.False);
        });
    }

    #endregion
}
