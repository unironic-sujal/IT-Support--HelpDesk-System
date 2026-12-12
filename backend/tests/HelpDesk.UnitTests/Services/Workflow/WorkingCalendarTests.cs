using HelpDesk.Api.Services.Workflow;
using Xunit;

namespace HelpDesk.UnitTests.Services.Workflow;

public class WorkingCalendarTests
{
    private static DateTimeOffset At(int day, int hour = 10) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nonsense,xx")]
    public void An_empty_or_unreadable_list_means_Monday_to_Friday(string? setting) =>
        Assert.Equal(WorkingCalendar.MondayToFriday, WorkingCalendar.Parse(setting));

    [Fact]
    public void A_list_of_days_is_read_whatever_the_case_and_spacing()
    {
        var days = WorkingCalendar.Parse("mon, WED ,Saturday");

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Saturday], days.OrderBy(day => day).ToArray());
    }

    [Theory]
    [InlineData(1, 2, 3)] // Tuesday plus 2 is Thursday
    [InlineData(1, 0, 1)]
    [InlineData(3, 2, 7)] // Thursday plus 2 skips the weekend: Monday
    [InlineData(4, 2, 8)] // Friday plus 2 is Tuesday
    [InlineData(5, 2, 8)] // Saturday plus 2: Monday is the first, Tuesday the second
    [InlineData(6, 1, 7)] // Sunday plus 1 is Monday
    [InlineData(4, 5, 11)] // Friday plus 5 is the next Friday
    public void Weekend_days_do_not_count(int startDay, int days, int expectedDay)
    {
        var due = WorkingCalendar.AddWorkingDays(At(startDay), days, WorkingCalendar.MondayToFriday);

        Assert.Equal(At(expectedDay), due);
    }

    [Fact]
    public void The_time_of_day_is_kept_and_a_different_offset_is_read_as_UTC()
    {
        var start = new DateTimeOffset(2026, 12, 4, 23, 30, 0, TimeSpan.FromHours(5.5)); // 18:00 UTC on Friday
        var due = WorkingCalendar.AddWorkingDays(start, 2, WorkingCalendar.MondayToFriday);

        Assert.Equal(new DateTimeOffset(2026, 12, 8, 18, 0, 0, TimeSpan.Zero), due);
    }

    [Fact]
    public void A_custom_working_week_is_respected()
    {
        var sundayToThursday = WorkingCalendar.Parse("Sun,Mon,Tue,Wed,Thu");

        // Thursday plus 1 working day is Sunday.
        Assert.Equal(At(6), WorkingCalendar.AddWorkingDays(At(3), 1, sundayToThursday));
    }
}
