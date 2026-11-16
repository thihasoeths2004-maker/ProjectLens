using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Shared;

// Page-owned, read-only calendar metadata shared by all of the task's date fields.
public sealed class CalendarDateCache
{
    private readonly Dictionary<int, Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>> >> years = [];

    public async Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>>> LoadAsync(
        int year, IWorkingCalendarService calendar, bool refresh = false)
    {
        if (year is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (refresh) years.Remove(year);
        if (!years.TryGetValue(year, out var request)) years[year] = request = ReadAsync(year, calendar);
        try { return await request; }
        catch
        {
            // A failed read must be retryable, and must not remove a newer refresh.
            if (years.TryGetValue(year, out var current) && ReferenceEquals(current, request)) years.Remove(year);
            throw;
        }
    }

    private static async Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>>> ReadAsync(
        int year, IWorkingCalendarService calendar)
    {
        var first = new DateTime(year, 1, 1);
        var last = new DateTime(year, 12, 31);
        if (year > 1) first = first.AddDays(-7);
        if (year < 9999) last = last.AddDays(7);
        return (await calendar.GetCalendarExceptionsAsync(first, last))
            .GroupBy(d => DateOnly.FromDateTime(d.Date))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<WorkingCalendarDto>)g.ToArray());
    }
}
