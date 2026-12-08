using System;

namespace TimeTracker.Models;

public enum TimeSegmentKind
{
    Work,
    TravelActive,
    TravelPassive
}

/// <summary>
///     A continuous block of a day of the Excel view. Start and end are full date times, so a block may begin on the day
///     before or end on the day after.
/// </summary>
/// <param name="Name">Identifies the block within the day, e.g. <c>work</c> or <c>active-before</c>, stable across recalculations</param>
public sealed record TimeSegment(TimeSegmentKind Kind, DateTime Start, DateTime End, string Name)
{
    public TimeSpan Duration => End - Start;
}

/// <summary>
///     A recorded travel with its real times
/// </summary>
public readonly record struct TravelRecord(TimeOnly Start, TimeOnly End, bool Passive)
{
    public TimeSpan Duration => End - Start;
}
