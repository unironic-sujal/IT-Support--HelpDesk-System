namespace HelpDesk.Api.Services.Workflow;

/// <summary>Counts working days for the approval reminder (DD-6). Working days come from the Calendar.WorkingDays setting, Monday to Friday by default.</summary>
public static class WorkingCalendar
{
    public static readonly IReadOnlySet<DayOfWeek> MondayToFriday = new HashSet<DayOfWeek>
    {
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
    };

    /// <summary>Reads "Mon,Tue,Wed". Unknown words are ignored; an empty or unreadable list means Monday to Friday.</summary>
    public static IReadOnlySet<DayOfWeek> Parse(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return MondayToFriday;
        }

        var days = new HashSet<DayOfWeek>();
        foreach (var part in setting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = Enum.GetValues<DayOfWeek>()
                .Cast<DayOfWeek?>()
                .FirstOrDefault(day => part.Length >= 3 && day!.Value.ToString().StartsWith(part, StringComparison.OrdinalIgnoreCase));
            if (match is { } day)
            {
                days.Add(day);
            }
        }

        return days.Count == 0 ? MondayToFriday : days;
    }

    /// <summary>
    /// The moment `days` working days after `start`, at the same time of day (UTC). Weekend days do not count: Friday 10:00
    /// plus 2 working days is Tuesday 10:00.
    /// </summary>
    public static DateTimeOffset AddWorkingDays(DateTimeOffset start, int days, IReadOnlySet<DayOfWeek> workingDays)
    {
        var current = start.ToUniversalTime();
        var remaining = days;
        while (remaining > 0)
        {
            current = current.AddDays(1);
            if (workingDays.Contains(current.DayOfWeek))
            {
                remaining--;
            }
        }

        return current;
    }
}
