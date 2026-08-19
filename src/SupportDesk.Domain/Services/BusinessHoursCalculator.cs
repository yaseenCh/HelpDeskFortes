namespace SupportDesk.Domain.Services;

/// <summary>Immutable description of a business schedule used for SLA math.</summary>
public sealed record BusinessSchedule(
    TimeZoneInfo TimeZone,
    IReadOnlyDictionary<DayOfWeek, (TimeOnly Start, TimeOnly End)> WorkingHours,
    IReadOnlySet<DateOnly> Holidays)
{
    public static BusinessSchedule Create(
        string timezoneId,
        IEnumerable<(DayOfWeek Day, TimeOnly Start, TimeOnly End)> hours,
        IEnumerable<DateOnly>? holidays = null)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        var dict = hours.ToDictionary(h => h.Day, h => (h.Start, h.End));
        return new BusinessSchedule(tz, dict, (holidays ?? []).ToHashSet());
    }

    /// <summary>24x7 schedule; used when no calendar is configured.</summary>
    public static BusinessSchedule TwentyFourSeven { get; } = new(
        TimeZoneInfo.Utc,
        Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => (new TimeOnly(0, 0), TimeOnly.MaxValue)),
        new HashSet<DateOnly>());
}

/// <summary>Pure business-hours arithmetic. All inputs/outputs are UTC;
/// the schedule's timezone is only used internally for day/hour boundaries.</summary>
public static class BusinessHoursCalculator
{
    private static bool IsWorkingDay(BusinessSchedule schedule, DateOnly localDate, out TimeOnly start, out TimeOnly end)
    {
        start = default;
        end = default;
        if (schedule.Holidays.Contains(localDate))
        {
            return false;
        }

        if (!schedule.WorkingHours.TryGetValue(localDate.DayOfWeek, out var window))
        {
            return false;
        }

        start = window.Start;
        end = window.End;
        return start < end;
    }

    /// <summary>Adds <paramref name="businessMinutes"/> of business time to <paramref name="startUtc"/>.</summary>
    public static DateTimeOffset AddBusinessMinutes(BusinessSchedule schedule, DateTimeOffset startUtc, double businessMinutes)
    {
        if (businessMinutes <= 0)
        {
            return startUtc;
        }

        var local = TimeZoneInfo.ConvertTime(startUtc, schedule.TimeZone);
        var remaining = TimeSpan.FromMinutes(businessMinutes);
        // Guard: never loop more than ~10 years of days.
        for (var i = 0; i < 3700; i++)
        {
            var date = DateOnly.FromDateTime(local.DateTime);
            if (IsWorkingDay(schedule, date, out var start, out var end))
            {
                var dayStart = date.ToDateTime(start);
                var dayEnd = EndOfWindow(date, end);
                var cursor = local.DateTime < dayStart ? dayStart : local.DateTime;
                if (cursor < dayEnd)
                {
                    var available = dayEnd - cursor;
                    if (available >= remaining)
                    {
                        var resultLocal = cursor + remaining;
                        return ToUtc(schedule, resultLocal);
                    }

                    remaining -= available;
                }
            }

            // Move to start of next day (local).
            var nextDate = date.AddDays(1);
            local = new DateTimeOffset(nextDate.ToDateTime(TimeOnly.MinValue), schedule.TimeZone.GetUtcOffset(nextDate.ToDateTime(TimeOnly.MinValue)));
        }

        throw new InvalidOperationException("Business time calculation exceeded the supported range.");
    }

    /// <summary>Business minutes elapsed between two UTC instants.</summary>
    public static double BusinessMinutesBetween(BusinessSchedule schedule, DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        if (toUtc <= fromUtc)
        {
            return 0;
        }

        var fromLocal = TimeZoneInfo.ConvertTime(fromUtc, schedule.TimeZone).DateTime;
        var toLocal = TimeZoneInfo.ConvertTime(toUtc, schedule.TimeZone).DateTime;

        double total = 0;
        var date = DateOnly.FromDateTime(fromLocal);
        var lastDate = DateOnly.FromDateTime(toLocal);
        for (var i = 0; i < 3700 && date <= lastDate; i++, date = date.AddDays(1))
        {
            if (!IsWorkingDay(schedule, date, out var start, out var end))
            {
                continue;
            }

            var windowStart = date.ToDateTime(start);
            var windowEnd = EndOfWindow(date, end);
            var from = fromLocal > windowStart ? fromLocal : windowStart;
            var to = toLocal < windowEnd ? toLocal : windowEnd;
            if (to > from)
            {
                total += (to - from).TotalMinutes;
            }
        }

        return total;
    }

    // TimeOnly.MaxValue is interpreted as "end of day" (exclusive midnight) so 24x7
    // schedules do not accumulate sub-millisecond drift across day boundaries.
    private static DateTime EndOfWindow(DateOnly date, TimeOnly end)
        => end == TimeOnly.MaxValue
            ? date.AddDays(1).ToDateTime(TimeOnly.MinValue)
            : date.ToDateTime(end);

    private static DateTimeOffset ToUtc(BusinessSchedule schedule, DateTime local)
    {
        var offset = schedule.TimeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
