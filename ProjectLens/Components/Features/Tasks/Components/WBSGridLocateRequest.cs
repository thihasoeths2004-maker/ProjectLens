using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Components;

public sealed record WBSGridLocateRequest(int ProjectId, int TaskId, int? ProjectPhaseId,
    WBSProgressCategory Category, bool ClearFilters = false);

public sealed record WBSGridLocateResult(bool Located, string? Message = null, bool NeedsClearFilters = false);

public static class WBSGridLocatePlanner
{
    public static WBSPhaseDTO? Phase(WBSProgressTaskDTO task, IReadOnlyList<WBSPhaseDTO> phases,
        IEnumerable<int> visiblePhaseIds, WBSGridLocateRequest request)
    {
        if (request.ProjectPhaseId is int requestedId)
            return task.Phases.Any(p => p.ProjectPhaseId == requestedId)
                ? phases.FirstOrDefault(p => p.ProjectPhaseId == requestedId) : null;

        IEnumerable<WBSProgressTaskPhaseDTO> candidates = task.Phases;
        if (request.Category == WBSProgressCategory.ManHourOverrun && task.Phases.Any(p => p.HasManHourOverrun))
            candidates = task.Phases.Where(p => p.HasManHourOverrun);
        else if (request.Category == WBSProgressCategory.DeadlineOverdue && task.UsesTodayForDeadline)
            candidates = task.Phases.Where(p => p.UsesTodayForDeadline && p.IsDeadlineOverdue == true);
        else if (request.Category == WBSProgressCategory.DeadlineOverdue && task.ActualDeliveryDate.HasValue)
            candidates = task.Phases.Where(p => p.Status != WBSDefaults.TASK_STATUS_CANCELLED &&
                p.ActualEndDate?.Date == task.ActualDeliveryDate.Value.Date);

        // Overall status may differ from the currently visible phase. Prefer a
        // phase that explains the requested status, rather than a completed one.
        else if (task.Phases.Any(p => WBSProgressTaskQuery.StatusCategory(p.Status) == request.Category))
            candidates = task.Phases.Where(p => WBSProgressTaskQuery.StatusCategory(p.Status) == request.Category);
        else if (request.Category == WBSProgressCategory.InProgress &&
            task.Phases.Any(p => p.Status is WBSDefaults.TASK_STATUS_NOT_STARTED or WBSDefaults.TASK_STATUS_ON_HOLD))
            candidates = task.Phases.Where(p => p.Status is WBSDefaults.TASK_STATUS_NOT_STARTED or WBSDefaults.TASK_STATUS_ON_HOLD);

        var candidateIds = candidates.Select(p => p.ProjectPhaseId).ToHashSet();
        var visible = visiblePhaseIds.ToHashSet();
        return phases.Where(p => p.ProjectPhaseId.HasValue && candidateIds.Contains(p.ProjectPhaseId.Value))
            .OrderBy(p => visible.Contains(p.PhaseId) ? 0 : 1).FirstOrDefault();
    }
}
