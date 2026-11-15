using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public sealed record ProjectCalendarMarker(DateOnly Date, bool IsStart, ProjectCalendarTaskDto Task);

public static class ProjectCalendarDates
{
    public static List<DateOnly> Grid(DateOnly month)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7;
        var start = first.AddDays(-offset);
        var count = ((offset + DateTime.DaysInMonth(month.Year, month.Month) + 6) / 7) * 7;
        return Enumerable.Range(0, count).Select(start.AddDays).ToList();
    }
    public static List<ProjectCalendarMarker> Markers(IEnumerable<ProjectCalendarTaskDto> tasks, bool actual, bool includeReviews, bool includeAllTasks = false)
    {
        var result = new List<ProjectCalendarMarker>();
        foreach (var task in tasks.Where(t => includeAllTasks || t.AssignedToMe || includeReviews && t.ReviewByMe))
        {
            var start = actual ? task.ActualStart : task.PlannedStart;
            var end = actual ? task.ActualEnd : task.PlannedEnd;
            if (start.HasValue && start.Value != DateTime.MinValue) result.Add(new(DateOnly.FromDateTime(start.Value), true, task));
            if (end.HasValue && end.Value != DateTime.MinValue) result.Add(new(DateOnly.FromDateTime(end.Value), false, task));
        }
        return result.DistinctBy(m => (m.Date,m.IsStart,m.Task.TaskId,m.Task.ProjectPhaseId)).OrderBy(m => m.Date).ThenBy(m => !m.IsStart).ThenBy(m => m.Task.Name).ToList();
    }
}
