using System.Globalization;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

// Derive periods from the business review date; audit edits never change reporting buckets.
public static class ExternalReviewRules
{
    public const string View = "externalreviews.view";
    public const string Add = "externalreviews.add";
    public const string Edit = "externalreviews.edit";
    public const string Delete = "externalreviews.delete";
    public const string Setup = "externalreviews.setup";
    public const string ProjectManagerRole = "Project Manager";

    // Project Managers have these External Review actions in their current team only.
    public static bool IsProjectManagerPermission(string permission) => permission is View or Add or Edit or Delete or Setup;

    public static DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(utcNow.ToOffset(TimeSpan.FromHours(6.5)).DateTime);
    public static DateOnly Monday(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static void ValidateRange(DateOnly start, DateOnly end)
    {
        if (start > end || end == DateOnly.MaxValue || end.DayNumber - start.DayNumber > 731)
            throw new InvalidOperationException("Choose a valid date range of up to 24 months.");
    }

    // Fill empty periods so monthly and Monday–Sunday charts share the same counts.
    public static IReadOnlyList<ExternalReviewPeriod> Periods(DateOnly start, DateOnly end,
        ExternalReviewInterval interval, IReadOnlyList<ExternalReviewDailyCount> counts)
    {
        ValidateRange(start, end);
        var result = new List<ExternalReviewPeriod>();
        var cursor = interval == ExternalReviewInterval.Weekly ? Monday(start) : new DateOnly(start.Year, start.Month, 1);
        while (cursor <= end)
        {
            var finish = interval == ExternalReviewInterval.Weekly ? DateOnly.FromDayNumber(Math.Min(cursor.DayNumber + 6, DateOnly.MaxValue.DayNumber))
                : new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
            var facts = counts.Where(x => x.Date >= start && x.Date <= end && x.Date >= cursor && x.Date <= finish).ToArray();
            var label = interval == ExternalReviewInterval.Weekly ? $"{cursor:yyyy-MM-dd} – {finish:yyyy-MM-dd}"
                : cursor.ToString("MMM yyyy", CultureInfo.InvariantCulture);
            result.Add(new(cursor, finish, label, cursor < start || finish > end, facts.Sum(x => x.Count),
                facts.GroupBy(x => x.ReviewPhaseId).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)),
                facts.GroupBy(x => x.CategoryId).ToDictionary(g => g.Key, g => g.Sum(x => x.Count))));
            if (finish >= end) break;
            cursor = finish.AddDays(1);
        }
        return result;
    }
}
