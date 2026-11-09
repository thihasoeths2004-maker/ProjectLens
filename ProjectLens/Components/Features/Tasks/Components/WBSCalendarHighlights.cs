using ProjectLens.Application.Interfaces.Services;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Components;

// Owned by the page: one lookup per visited year, shared by filters and editors.
public sealed class WBSCalendarHighlights
{
    private readonly Dictionary<int, Task<HashSet<DateTime>>> years = new();
    public Task<HashSet<DateTime>> LoadAsync(int year, IWorkingCalendarService service)
    {
        if (years.TryGetValue(year, out var cached)) return cached;
        var request = LoadYearAsync(year, service);
        years[year] = request;
        return request;
    }

    private static async Task<HashSet<DateTime>> LoadYearAsync(int year, IWorkingCalendarService service)
    {
        var start = new DateTime(year, 1, 1);
        var end = new DateTime(year, 12, 31);
        // Include the adjacent days displayed in the first and last month grids.
        if (year > 1) start = start.AddDays(-7);
        if (year < 9999) end = end.AddDays(7);
        return (await service.GetCalendarExceptionsAsync(start, end))
            .Where(day => day.IsNonWorkingDay).Select(day => day.Date.Date).ToHashSet();
    }

    public static void Render(DateRenderEventArgs args, HashSet<DateTime> holidays)
    {
        if (args.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || holidays.Contains(args.Date.Date))
        {
            args.Attributes["style"] = "background-color:#fee2e2;color:#dc2626;font-weight:600;";
            args.Attributes["title"] = "Non-business day";
        }
    }
}
