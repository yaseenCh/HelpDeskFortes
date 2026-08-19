using SupportDesk.Domain.Services;
using Xunit;

namespace SupportDesk.UnitTests.Domain;

public class BusinessHoursCalculatorTests
{
    // Asia/Dubai is UTC+4, no DST. Mon-Fri 08:00-17:00.
    private static BusinessSchedule DubaiSchedule(params DateOnly[] holidays) => BusinessSchedule.Create(
        "Asia/Dubai",
        new[]
        {
            (DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(17, 0)),
            (DayOfWeek.Tuesday, new TimeOnly(8, 0), new TimeOnly(17, 0)),
            (DayOfWeek.Wednesday, new TimeOnly(8, 0), new TimeOnly(17, 0)),
            (DayOfWeek.Thursday, new TimeOnly(8, 0), new TimeOnly(17, 0)),
            (DayOfWeek.Friday, new TimeOnly(8, 0), new TimeOnly(17, 0)),
        },
        holidays);

    private static DateTimeOffset DubaiTime(int y, int mo, int d, int h, int mi)
        => new(new DateTime(y, mo, d, h, mi, 0), TimeSpan.FromHours(4));

    [Fact]
    public void Before_opening_time_clock_starts_at_open()
    {
        // Monday 2026-01-05 06:00 Dubai + 60 business minutes => 09:00 Dubai.
        var start = DubaiTime(2026, 1, 5, 6, 0);
        var due = BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 60);
        Assert.Equal(DubaiTime(2026, 1, 5, 9, 0).ToUniversalTime(), due);
    }

    [Fact]
    public void After_closing_time_rolls_to_next_day()
    {
        // Monday 18:00 Dubai + 30 min => Tuesday 08:30.
        var start = DubaiTime(2026, 1, 5, 18, 0);
        var due = BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 30);
        Assert.Equal(DubaiTime(2026, 1, 6, 8, 30).ToUniversalTime(), due);
    }

    [Fact]
    public void Weekend_is_skipped()
    {
        // Friday 16:30 + 60 min => 30 min Friday, 30 min Monday => Monday 08:30.
        var start = DubaiTime(2026, 1, 9, 16, 30);
        var due = BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 60);
        Assert.Equal(DubaiTime(2026, 1, 12, 8, 30).ToUniversalTime(), due);
    }

    [Fact]
    public void Holiday_is_skipped()
    {
        // Tuesday 2026-01-06 is a holiday. Monday 16:30 + 60 => Wednesday 08:30.
        var schedule = DubaiSchedule(new DateOnly(2026, 1, 6));
        var start = DubaiTime(2026, 1, 5, 16, 30);
        var due = BusinessHoursCalculator.AddBusinessMinutes(schedule, start, 60);
        Assert.Equal(DubaiTime(2026, 1, 7, 8, 30).ToUniversalTime(), due);
    }

    [Fact]
    public void Year_boundary_is_handled()
    {
        // Wednesday 2025-12-31 16:00 + 120 min => 60 Wed + 60 Thu 2026-01-01 => Thu 09:00.
        var start = DubaiTime(2025, 12, 31, 16, 0);
        var due = BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 120);
        Assert.Equal(DubaiTime(2026, 1, 1, 9, 0).ToUniversalTime(), due);
    }

    [Fact]
    public void Timezone_conversion_is_respected()
    {
        // 2026-01-05 03:00 UTC = 07:00 Dubai (before open). +15 min => 08:15 Dubai = 04:15 UTC.
        var start = new DateTimeOffset(2026, 1, 5, 3, 0, 0, TimeSpan.Zero);
        var due = BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 15);
        Assert.Equal(new DateTimeOffset(2026, 1, 5, 4, 15, 0, TimeSpan.Zero), due);
    }

    [Fact]
    public void Elapsed_business_minutes_across_weekend()
    {
        // Friday 16:00 -> Monday 09:00 = 60 (Fri) + 60 (Mon) = 120 minutes.
        var from = DubaiTime(2026, 1, 9, 16, 0);
        var to = DubaiTime(2026, 1, 12, 9, 0);
        Assert.Equal(120, BusinessHoursCalculator.BusinessMinutesBetween(DubaiSchedule(), from, to), 3);
    }

    [Fact]
    public void Elapsed_is_zero_outside_business_hours()
    {
        var from = DubaiTime(2026, 1, 10, 10, 0); // Saturday
        var to = DubaiTime(2026, 1, 11, 15, 0);   // Sunday
        Assert.Equal(0, BusinessHoursCalculator.BusinessMinutesBetween(DubaiSchedule(), from, to));
    }

    [Fact]
    public void TwentyFourSeven_schedule_adds_wall_clock_minutes()
    {
        var start = new DateTimeOffset(2026, 3, 14, 22, 0, 0, TimeSpan.Zero);
        var due = BusinessHoursCalculator.AddBusinessMinutes(BusinessSchedule.TwentyFourSeven, start, 240);
        Assert.Equal(start.AddMinutes(240), due);
    }

    [Fact]
    public void Zero_or_negative_minutes_returns_start()
    {
        var start = DubaiTime(2026, 1, 5, 10, 0);
        Assert.Equal(start, BusinessHoursCalculator.AddBusinessMinutes(DubaiSchedule(), start, 0));
    }
}
