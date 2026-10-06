using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class WorkingDayCalculator
{
    private static bool IsWeekday(DateTime date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    private static HashSet<DateTime> NonWorkingDates(IEnumerable<WorkingCalendarDto>? calendar) =>
        calendar?.Where(entry => entry.IsNonWorkingDay).Select(entry => entry.Date.Date).ToHashSet() ?? [];

    public static int CountWorkingDays(DateTime start, DateTime end,
        IEnumerable<WorkingCalendarDto>? calendar = null)
    {
        if (end.Date < start.Date) return 0;
        var days = (end.Date - start.Date).Days + 1;
        var workingDays = days / 7 * 5;
        for (var offset = 0; offset < days % 7; offset++)
        {
            var weekday = ((int)start.DayOfWeek + offset) % 7;
            if (weekday is not (0 or 6)) workingDays++;
        }
        // Normalize and deduplicate dates; a holiday on a weekend is already excluded.
        return workingDays - NonWorkingDates(calendar).Count(date =>
            date >= start.Date && date <= end.Date && IsWeekday(date));
    }

    public static List<DateTime> GetWorkingDays(DateTime start, DateTime end,
        IEnumerable<WorkingCalendarDto>? calendar = null)
    {
        var result = new List<DateTime>();
        if (end.Date < start.Date) return result;
        var excluded = NonWorkingDates(calendar);
        for (var date = start.Date; ; date = date.AddDays(1))
        {
            if (IsWeekday(date) && !excluded.Contains(date)) result.Add(date);
            if (date == end.Date) break;
        }
        return result;
    }
}
