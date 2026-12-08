using System;
using System.Collections.Generic;
using System.Linq;

namespace TimeTracker.Models;

/// <summary>
///     A day of the Excel view: the work time including its break, with the travel times before and after it
/// </summary>
public class TimeRecordExcel
{
    public DateOnly Date { get; init; }

    /// <summary>
    ///     Break contained in the work block
    /// </summary>
    public int BreakMinutes { get; init; }

    /// <summary>
    ///     The blocks of the day, sorted by time and without overlap
    /// </summary>
    public IReadOnlyList<TimeSegment> Segments { get; init; } = [];

    private TimeSegment? Work => Segments.FirstOrDefault(_ => _.Kind == TimeSegmentKind.Work);

    public TimeOnly? Start => ToTime(Work?.Start);
    public TimeOnly? End => ToTime(Work?.End);

    /// <summary>
    ///     First start and last end of the active travel, which includes the work time if it is travelled before and after
    /// </summary>
    public TimeOnly? TravelActiveStart => ToTime(First(TimeSegmentKind.TravelActive));

    public TimeOnly? TravelActiveEnd => ToTime(Last(TimeSegmentKind.TravelActive));
    public TimeOnly? TravelPassiveStart => ToTime(First(TimeSegmentKind.TravelPassive));
    public TimeOnly? TravelPassiveEnd => ToTime(Last(TimeSegmentKind.TravelPassive));

    // The texts mark a time on the day before or after with (-1) or (+1)
    public string? StartText => Format(Work?.Start);
    public string? EndText => Format(Work?.End);
    public string? TravelActiveStartText => Format(First(TimeSegmentKind.TravelActive));
    public string? TravelActiveEndText => Format(Last(TimeSegmentKind.TravelActive));
    public string? TravelPassiveStartText => Format(First(TimeSegmentKind.TravelPassive));
    public string? TravelPassiveEndText => Format(Last(TimeSegmentKind.TravelPassive));

    /// <summary>
    ///     The break as h:mm, empty without work
    /// </summary>
    public string? BreakText => Work is null ? null : $"{BreakMinutes / 60}:{BreakMinutes % 60:00}";

    private DateTime? First(TimeSegmentKind kind)
    {
        return Segments.Where(_ => _.Kind == kind).Select(_ => (DateTime?)_.Start).Min();
    }

    private DateTime? Last(TimeSegmentKind kind)
    {
        return Segments.Where(_ => _.Kind == kind).Select(_ => (DateTime?)_.End).Max();
    }

    private static TimeOnly? ToTime(DateTime? value)
    {
        return value is { } time ? TimeOnly.FromDateTime(time) : null;
    }

    private string? Format(DateTime? value)
    {
        if (value is not { } time) return null;

        var days = DateOnly.FromDateTime(time).DayNumber - Date.DayNumber;
        return days == 0 ? $"{time:HH:mm}" : $"{time:HH:mm} ({days:+0;-0})";
    }
}
