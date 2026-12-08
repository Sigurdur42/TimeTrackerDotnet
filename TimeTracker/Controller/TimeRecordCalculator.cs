using System;
using System.Collections.Generic;
using System.Linq;
using TimeTracker.Models;

namespace TimeTracker.Controller;

public class TimeRecordCalculator
{
    public const double DefaultDailyTargetHours = WorkingTimeRules.DefaultDailyTargetHours;

    private readonly WorkingTimeRules[] _rules;

    /// <param name="dailyTargetHours">Target working hours of a weekday, used by the rules since <see cref="WorkingTimeRules.Rules2026Start" /></param>
    public TimeRecordCalculator(double dailyTargetHours = DefaultDailyTargetHours) : this(WorkingTimeRules.CreateDefault(dailyTargetHours))
    {
    }

    /// <param name="rules">The rule sets, the first one must be valid from the earliest recorded day</param>
    public TimeRecordCalculator(IEnumerable<WorkingTimeRules> rules)
    {
        _rules = rules.OrderBy(_ => _.ValidFrom).ToArray();
        if (_rules.Length == 0) throw new ArgumentException("At least one rule set is needed", nameof(rules));
    }

    /// <summary>
    ///     The rule set valid on the given day
    /// </summary>
    public WorkingTimeRules GetRules(DateOnly date)
    {
        var result = _rules[0];
        foreach (var rules in _rules)
            if (rules.ValidFrom <= date)
                result = rules;

        return result;
    }

    /// <summary>
    ///     Target working minutes of a weekday on the given day
    /// </summary>
    public decimal GetDailyTargetMinutes(DateOnly date)
    {
        return GetRules(date).DailyTargetMinutes;
    }

    public TimeRecordCategorized[] CalculateCategorySummary(TimeRecord[] timeRecords)
    {
        var result = new List<TimeRecordCategorized>();

        foreach (var dateGroup in timeRecords.GroupBy(_ => _.Date))
        foreach (var item in dateGroup.GroupBy(_ => _.Category, StringComparer.OrdinalIgnoreCase))
        {
            double work = 0, travelActive = 0, travelPassive = 0;
            foreach (var record in item)
            {
                var minutes = record.Duration.TotalMinutes;
                if (record.TravelActive) travelActive += minutes;
                else if (record.TravelPassive) travelPassive += minutes;
                else work += minutes;
            }

            result.Add(new TimeRecordCategorized
            {
                Date = dateGroup.Key,
                Category = item.Key,
                WorkMinutes = (decimal)work,
                TravelActiveMinutes = (decimal)travelActive,
                TravelPassiveMinutes = (decimal)travelPassive
            });
        }

        return result.ToArray();
    }

    public TimeRecordByDay[] CalculateByDay(TimeRecord[] timeRecords)
    {
        var result = new List<TimeRecordByDay>();
        foreach (var dateGroup in timeRecords.GroupBy(_ => _.Date))
        {
            double workSum = 0, travelActiveSum = 0, travelPassiveSum = 0, forceOvertimeSum = 0, flextimeSum = 0, sickSum = 0, payoutSum = 0;
            TimeOnly? firstStart = null, firstWorkStart = null, lastWorkEnd = null;
            var travel = new List<TravelRecord>();

            foreach (var record in dateGroup)
            {
                var minutes = record.Duration.TotalMinutes;
                if (record.IsFlextime)
                {
                    flextimeSum += minutes;
                    continue;
                }

                if (record.IsPayout)
                {
                    payoutSum += record.PayoutDuration.TotalMinutes;
                    continue;
                }

                if (record.IsSick)
                {
                    sickSum += minutes;
                    continue;
                }

                if (record.TravelActive || record.TravelPassive)
                {
                    if (record.TravelActive) travelActiveSum += minutes;
                    else travelPassiveSum += minutes;
                    travel.Add(new TravelRecord(record.Start, record.End, record.TravelPassive));
                }
                else
                {
                    workSum += minutes;
                    if (firstWorkStart is null || record.Start < firstWorkStart) firstWorkStart = record.Start;
                    if (lastWorkEnd is null || record.End > lastWorkEnd) lastWorkEnd = record.End;
                }

                if (record.AllOvertime) forceOvertimeSum += minutes;
                if (firstStart is null || record.Start < firstStart) firstStart = record.Start;
            }

            var day = new TimeRecordByDay
            {
                Date = dateGroup.Key,
                TravelActiveMinutes = (decimal)travelActiveSum,
                TravelPassiveMinutes = (decimal)travelPassiveSum,
                WorkMinutes = (decimal)workSum,
                FlextimeMinutes = (decimal)flextimeSum,
                SickMinutes = (decimal)sickSum,
                PayoutMinutes = (decimal)payoutSum,
                Start = firstWorkStart ?? firstStart ?? TimeOnly.MinValue,
                WorkEnd = lastWorkEnd,
                Travel = travel
            };

            var forceOvertime = (decimal)forceOvertimeSum;

            // Flextime only counts on days without work or travel. Otherwise the missing time is already
            // part of the working time compared to the target hours. A day sick for the rest is compared to the target.
            if (firstStart is null && (flextimeSum > 0 || sickSum <= 0))
                day.OvertimeMinutes = -day.FlextimeMinutes;
            else
                ApplyRules(day, forceOvertime, GetRules(day.Date));

            // Overtime paid out is subtracted independent of the rest of the day. A day with a payout only has no target.
            day.OvertimeMinutes -= day.PayoutMinutes;

            result.Add(day);
        }

        return result.ToArray();
    }

    /// <summary>
    ///     Credits the recorded time of the day according to the rules: limits work and active travel, adds the weekend
    ///     surcharge, limits passive travel and calculates the overtime.
    /// </summary>
    private static void ApplyRules(TimeRecordByDay day, decimal forceOvertime, WorkingTimeRules rules)
    {
        var work = day.WorkMinutes + day.TravelActiveMinutes;
        var creditedWork = rules.MaxWorkMinutes is { } maxWork ? Math.Min(work, maxWork) : work;
        day.MaxWorkMinutes = rules.MaxWorkMinutes;
        day.WorkCapLossMinutes = work - creditedWork;

        var surchargeFactor = day.Date.DayOfWeek switch
        {
            DayOfWeek.Saturday => rules.SaturdaySurcharge,
            DayOfWeek.Sunday => rules.SundaySurcharge,
            _ => 0m
        };
        day.SurchargeMinutes = creditedWork * surchargeFactor;

        var passive = day.TravelPassiveMinutes;
        decimal creditedPassive;
        if (work <= 0)
            creditedPassive = rules.LimitPassiveTravelWithoutWorkToTarget ? Math.Min(passive, rules.DailyTargetMinutes) : passive;
        else if (rules.FullPassiveTravelWithWorkMinutes is { } fullPassive)
            creditedPassive = Math.Min(passive, fullPassive) + Math.Max(passive - fullPassive, 0) * rules.ReducedPassiveTravelFactor;
        else
            creditedPassive = passive;
        day.PassiveTravelLossMinutes = passive - creditedPassive;

        // Sickness is credited on weekdays only, as there is no target on weekends. It is not work, so it is
        // neither limited nor surcharged.
        var creditedSick = day.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 0 : day.SickMinutes;

        var credited = creditedWork + day.SurchargeMinutes + creditedPassive + creditedSick;
        day.OvertimeMinutes = CalculateOvertime(day.Date, credited, Math.Min(forceOvertime, credited), rules.DailyTargetMinutes);
    }

    /// <summary>
    ///     On weekends all time is overtime, on weekdays the time beyond the target. Time marked as all overtime is not
    ///     compared to the target.
    /// </summary>
    private static decimal CalculateOvertime(DateOnly date, decimal total, decimal forceOvertime, decimal targetMinutes)
    {
        var totalNormal = total - forceOvertime;
        return date.DayOfWeek switch
        {
            DayOfWeek.Sunday or DayOfWeek.Saturday => total,
            _ => forceOvertime > 0 ? forceOvertime + (totalNormal > 0 ? totalNormal - targetMinutes : 0) : totalNormal - targetMinutes
        };
    }

    public TimeRecordByMonth[] CalculateByMonth(TimeRecordByDay[] timeRecords)
    {
        return timeRecords
            .GroupBy(_ => (_.Date.Year, _.Date.Month))
            .Select(dateGroup => new TimeRecordByMonth
            {
                Date = dateGroup.First().Date,
                OvertimeMinutes = dateGroup.Sum(_ => _.OvertimeMinutes)
            })
            .ToArray();
    }

    /// <summary>
    ///     Sets the overtime accumulated within each week (Monday to Sunday) and marks the last recorded day of each week.
    ///     <paramref name="days" /> must be sorted ascending by date.
    /// </summary>
    public void CalculateWeeklyTotals(TimeRecordByDay[] days)
    {
        var total = TimeSpan.Zero;
        TimeRecordByDay? lastDay = null;
        foreach (var day in days)
        {
            // Compare the weeks instead of looking for a Monday, as the Monday may have no record (e.g. holiday)
            if (lastDay != null && GetStartOfWeek(day.Date) != GetStartOfWeek(lastDay.Date))
            {
                lastDay.IsLastOfWeek = true;
                total = TimeSpan.Zero;
            }

            total += day.Overtime;
            day.OvertimeThisWeek = total;

            lastDay = day;
        }

        if (lastDay != null) lastDay.IsLastOfWeek = true;
    }

    /// <summary>
    ///     Sets the overtime accumulated since the first month. <paramref name="months" /> must be sorted ascending by date.
    /// </summary>
    public void CalculateRunningTotals(TimeRecordByMonth[] months)
    {
        var total = TimeSpan.Zero;
        foreach (var month in months)
        {
            total += month.Overtime;
            month.OvertimeTotal = total;
        }
    }

    private static DateOnly GetStartOfWeek(DateOnly date)
    {
        return date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    }

    public decimal CalculateTotalOvertime(IEnumerable<TimeRecordByMonth> records)
    {
        return records.Sum(m => m.OvertimeMinutes);
    }

    public TimeRecordExcel[] CalculateExcel(TimeRecordByDay[] timeRecords)
    {
        // Days with flextime, sickness or payout only have no times to be entered
        return timeRecords
            .Where(_ => _.WorkMinutes > 0 || _.TravelActiveMinutes > 0 || _.TravelPassiveMinutes > 0 || (_.FlextimeMinutes == 0 && _.SickMinutes == 0 && _.PayoutMinutes == 0))
            .Select(CreateExcel)
            .ToArray();
    }

    /// <summary>
    ///     The blocks of a day without gaps: the work time starts with the first work and contains the break. Travel before
    ///     the first work is put before it, travel after the last work after it, each in the recorded order. Travel between
    ///     work, and travel without known times, is split into halves before and after the work.
    ///     A day without work starts with its first record, its travel follows in the recorded order.
    /// </summary>
    private static TimeRecordExcel CreateExcel(TimeRecordByDay day)
    {
        var workMinutes = ToMinutes(day.WorkMinutes);
        var start = day.Date.ToDateTime(day.Start);
        var isTravelOnly = workMinutes <= 0 && (day.TravelActiveMinutes > 0 || day.TravelPassiveMinutes > 0);

        if (isTravelOnly)
        {
            var parts = day.Travel.Count > 0
                ? day.Travel.OrderBy(_ => _.Start).Select(_ => new TravelPart(_.Passive, ToMinutes((decimal)_.Duration.TotalMinutes))).ToList()
                : [new TravelPart(false, ToMinutes(day.TravelActiveMinutes)), new TravelPart(true, ToMinutes(day.TravelPassiveMinutes))];
            return new TimeRecordExcel { Date = day.Date, Segments = Place(parts, start, "") };
        }

        var workStart = day.Start.ToTimeSpan();
        var workEnd = (day.WorkEnd ?? day.Start.AddMinutes(workMinutes)).ToTimeSpan();
        if (workEnd < workStart) workEnd += TimeSpan.FromDays(1);

        var before = new List<(TimeSpan Start, TravelPart Part)>();
        var after = new List<(TimeSpan Start, TravelPart Part)>();
        int betweenActive = 0, betweenPassive = 0;

        if (day.Travel.Count > 0)
        {
            foreach (var travel in day.Travel)
            {
                var travelStart = travel.Start.ToTimeSpan();
                var travelEnd = travelStart + travel.Duration;
                var total = ToMinutes((decimal)travel.Duration.TotalMinutes);
                var beforeMinutes = Math.Max(ToMinutes((decimal)(Min(travelEnd, workStart) - travelStart).TotalMinutes), 0);
                var afterMinutes = Math.Max(ToMinutes((decimal)(travelEnd - Max(travelStart, workEnd)).TotalMinutes), 0);
                var betweenMinutes = Math.Max(total - beforeMinutes - afterMinutes, 0);

                if (beforeMinutes > 0) before.Add((travelStart, new TravelPart(travel.Passive, beforeMinutes)));
                if (afterMinutes > 0) after.Add((Max(travelStart, workEnd), new TravelPart(travel.Passive, afterMinutes)));
                if (travel.Passive) betweenPassive += betweenMinutes;
                else betweenActive += betweenMinutes;
            }
        }
        else
        {
            betweenActive = ToMinutes(day.TravelActiveMinutes);
            betweenPassive = ToMinutes(day.TravelPassiveMinutes);
        }

        // The halves of the travel between are put next to the work, the active travel innermost. Odd minutes go after the work.
        var beforeParts = before.OrderBy(_ => _.Start).Select(_ => _.Part)
            .Append(new TravelPart(true, betweenPassive / 2))
            .Append(new TravelPart(false, betweenActive / 2))
            .ToList();
        var afterParts = after.OrderBy(_ => _.Start).Select(_ => _.Part)
            .Prepend(new TravelPart(true, betweenPassive - betweenPassive / 2))
            .Prepend(new TravelPart(false, betweenActive - betweenActive / 2))
            .ToList();

        var breakMinutes = WorkingTimeRules.GetBreakMinutes(workMinutes + ToMinutes(day.TravelActiveMinutes));
        var work = new TimeSegment(TimeSegmentKind.Work, start, start.AddMinutes(workMinutes + breakMinutes), "work");
        var beforeMinutesTotal = beforeParts.Sum(_ => _.Minutes);

        return new TimeRecordExcel
        {
            Date = day.Date,
            BreakMinutes = breakMinutes,
            Segments = [.. Place(beforeParts, start.AddMinutes(-beforeMinutesTotal), "-before"), work, .. Place(afterParts, work.End, "-after")]
        };

        static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
        static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    }

    private readonly record struct TravelPart(bool Passive, int Minutes);

    /// <summary>
    ///     Puts the travel parts one after the other from <paramref name="start" />, joining parts of the same kind. The
    ///     name of a block is its kind and the suffix, a further block of the same kind gets a number.
    /// </summary>
    private static List<TimeSegment> Place(IEnumerable<TravelPart> parts, DateTime start, string suffix)
    {
        var result = new List<TimeSegment>();
        var count = new Dictionary<TimeSegmentKind, int>();
        foreach (var part in parts.Where(_ => _.Minutes > 0))
        {
            var kind = part.Passive ? TimeSegmentKind.TravelPassive : TimeSegmentKind.TravelActive;
            var end = start.AddMinutes(part.Minutes);
            if (result.Count > 0 && result[^1].Kind == kind)
            {
                result[^1] = result[^1] with { End = end };
            }
            else
            {
                var number = count[kind] = count.GetValueOrDefault(kind) + 1;
                var name = (part.Passive ? "passive" : "active") + suffix + (number > 1 ? $"-{number}" : "");
                result.Add(new TimeSegment(kind, start, end, name));
            }

            start = end;
        }

        return result;
    }

    private static int ToMinutes(decimal minutes)
    {
        return (int)Math.Round(minutes, MidpointRounding.AwayFromZero);
    }
}
