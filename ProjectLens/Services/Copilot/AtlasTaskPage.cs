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
    {
        var offset = Math.Max(0, skip);
        var limit = Math.Clamp(take, 1, 100);
        // Match at phase level, but retain all phases of each matching task.
        var groups = details.GroupBy(d => d.TaskId)
            .Where(g => g.Any(d =>
                (!status.HasValue || d.TaskStatus == status.Value) &&
                (!assigneeId.HasValue || d.StaffId == assigneeId.Value) &&
                (!reviewerId.HasValue || d.InternalReviewerId == reviewerId.Value) &&
                (string.IsNullOrWhiteSpace(phaseName) ||
                    string.Equals(d.ProjectPhase?.PhaseMaster?.Name, phaseName.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(taskName) ||
                    (d.Task?.Name?.Contains(taskName.Trim(), StringComparison.OrdinalIgnoreCase) ?? false))))
            .OrderBy(g => g.Key).ToList();
        var selected = groups.Skip(offset).Take(limit).ToList();
        return new(selected.SelectMany(g => g.OrderBy(d => d.Id)).ToList(),
            groups.Count, offset, limit, selected.Count);
    }
}
