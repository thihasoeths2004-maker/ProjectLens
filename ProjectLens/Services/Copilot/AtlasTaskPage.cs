using ProjectLens.Domain.Entities;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Filter and count complete task groups before selecting a bounded detail page.
internal sealed record AtlasTaskPage(
    List<TaskDetail> Details, int TotalCount, int Offset, int Limit, int ReturnedCount)
{
    internal bool HasMore => Offset + ReturnedCount < TotalCount;
    internal int? NextOffset => HasMore ? Offset + ReturnedCount : null;

    internal static AtlasTaskPage Create(IEnumerable<TaskDetail> details,
        int skip = 0, int take = 100, byte? status = null,
        int? assigneeId = null, int? reviewerId = null,
        string? phaseName = null, string? taskName = null)
        => CreateFiltered(details, new AtlasTaskQuery { Skip = skip, Take = take, Status = status,
            AssigneeId = assigneeId, ReviewerId = reviewerId, PhaseName = phaseName, TaskName = taskName });

    internal static AtlasTaskPage CreateFiltered(IEnumerable<TaskDetail> details, AtlasTaskQuery query,
        Func<TaskDetail, bool>? customFilter = null) => CreateCore(details, query, customFilter, false);

    internal static AtlasTaskPage CreateAll(IEnumerable<TaskDetail> details, AtlasTaskQuery query,
        Func<TaskDetail, bool>? customFilter = null) => CreateCore(details, query, customFilter, true);

    // Link destinations also need to know which phase satisfied the criteria.
    // Task matching and phase projection share the same conditions.
    internal static AtlasTaskPage CreateMatches(IEnumerable<TaskDetail> details, AtlasTaskQuery query,
        Func<TaskDetail, bool>? customFilter = null) => CreateCore(details, query, customFilter, true, true);

    private static AtlasTaskPage CreateCore(IEnumerable<TaskDetail> details, AtlasTaskQuery query,
        Func<TaskDetail, bool>? customFilter, bool all, bool matchingPhasesOnly = false)
    {
        var offset = all ? 0 : Math.Max(0, query.Skip);
        AtlasTaskQuery.ValidateMatchLevel(query);
        var limit = all ? int.MaxValue : Math.Clamp(query.Take, 1, 100);
        var start = AtlasTaskQuery.Day(query.Start);
        var end = AtlasTaskQuery.Day(query.End);
        if (start > end) throw new ArgumentException("The date range is reversed.");
        if (query.Status > 4) throw new ArgumentException("Unknown task status.");
        if (!new[] { "plannedStart", "plannedEnd", "actualStart", "actualEnd" }.Contains(query.DateField))
            throw new ArgumentException("Unsupported task date field.");
        DateTime? Date(TaskDetail d) => query.DateField switch {
            "plannedStart" => d.PlanStartDate, "actualStart" => d.ActualStartDate,
            "actualEnd" => d.ActualEndDate, _ => d.PlanEndDate };
        bool Matches(TaskDetail d) =>
                (!query.EffortOverrunOnly || query.MatchLevel == "task" ||
                    d.TaskStatus != 4 && AtlasTaskQuery.RecordedOverrun([d]) > 0) &&
                (!query.Status.HasValue || d.TaskStatus == query.Status.Value) &&
                (!query.OpenOnly || d.TaskStatus is 0 or 1 or 3) &&
                (!query.AssigneeId.HasValue || d.StaffId == query.AssigneeId.Value) &&
                (!query.ReviewerId.HasValue || d.InternalReviewerId == query.ReviewerId.Value) &&
                (string.IsNullOrWhiteSpace(query.PhaseName) ||
                    string.Equals(d.ProjectPhase?.PhaseMaster?.Name, query.PhaseName.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(query.TaskName) ||
                    (d.Task?.Name?.Contains(query.TaskName.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)) &&
                (!start.HasValue || Date(d)?.Date >= start) &&
                (!end.HasValue || Date(d)?.Date <= end) && (customFilter?.Invoke(d) ?? true);
        var groups = details.GroupBy(d => d.TaskId)
            .Where(g => g.Any(Matches))
            .Where(g => !query.EffortOverrunOnly || query.MatchLevel == "phase" || AtlasTaskQuery.RecordedOverrun(g.Where(Matches)) > 0)
            .OrderBy(g => g.Key).ToList();
        IEnumerable<TaskDetail> SortRecords(IGrouping<int, TaskDetail> group) =>
            matchingPhasesOnly || !query.IncludeAllPhases ? group.Where(Matches) : group;
        Func<IGrouping<int, TaskDetail>, IComparable?> sort = query.SortBy switch
        {
            "taskId" => g => g.Key, "name" => g => g.First().Task?.Name,
            "plannedEnd" => g => SortRecords(g).Max(d => d.PlanEndDate), "actualEnd" => g => SortRecords(g).Max(d => d.ActualEndDate),
            "plannedHours" => g => SortRecords(g).Any(d => d.ManHours.HasValue) ? SortRecords(g).Sum(d => d.ManHours) : null,
            "actualHours" => g => SortRecords(g).Any(d => d.ActualManHours.HasValue) ? SortRecords(g).Sum(d => d.ActualManHours) : null,
            "overrunHours" => g => AtlasTaskQuery.RecordedOverrun(g.Where(Matches)),
            _ => throw new ArgumentException("Sort by taskId, name, plannedEnd, actualEnd, plannedHours, actualHours, or overrunHours.")
        };
        groups = (query.Descending ? groups.OrderByDescending(sort) : groups.OrderBy(sort))
            .ThenBy(g => g.Key).ToList();
        if (groups.Count > 0 && offset >= groups.Count) offset = 0;
        var selected = groups.Skip(offset).Take(limit).ToList();
        return new(selected.SelectMany(g => (matchingPhasesOnly || !query.IncludeAllPhases ? g.Where(Matches) : g).OrderBy(d => d.Id)).ToList(),
            groups.Count, offset, limit, selected.Count);
    }
}
