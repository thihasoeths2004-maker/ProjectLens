using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class TaskCreationValidation
{
    public static List<TaskPhaseCreateDto> GetIncludedPhases(IEnumerable<TaskPhaseCreateDto>? phases)
    {
        var included = phases?.Where(phase => phase.IsIncluded).ToList() ?? [];
        if (included.Count == 0)
            throw new ArgumentException("Select at least one phase for this task.", nameof(phases));
        if (included.Select(phase => phase.ProjectPhaseId).Distinct().Count() != included.Count)
            throw new ArgumentException("Each selected phase must appear only once.", nameof(phases));
        return included;
    }

    public static List<string> ValidatePhase(TaskPhaseCreateDto phase) => ValidatePhase(phase, requireAssignee: true);

    public static List<string> ValidatePhase(TaskPhaseCreateDto phase, bool requireAssignee)
    {
        var values = new WBSPhaseValuesDTO
        {
            AssigneeId = phase.StaffId, InternalReviewerId = phase.InternalReviewerId,
            PlanStartDate = phase.PlanStartDate, PlanEndDate = phase.PlanEndDate,
            ActualStartDate = phase.ActualStartDate, ActualEndDate = phase.ActualEndDate,
            PlanManHour = phase.ManHours, ActualManHour = phase.ActualManHours,
            TaskStatus = phase.TaskStatus, Remark = phase.Remark
        };
        var errors = WBSRowEditing.ValidateFields(values, [])
            .Where(issue => requireAssignee || phase.StaffId.HasValue || issue.Property != nameof(WBSTaskDetailDTO.AssigneeName))
            .Select(issue => issue.Message).ToList();
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS && !phase.ActualStartDate.HasValue)
            errors.Add("Actual start date is required when the phase is In progress.");
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_NOT_STARTED &&
            (phase.ActualStartDate.HasValue || phase.ActualEndDate.HasValue || phase.ActualManHours is > 0))
            errors.Add("A Not started phase cannot have actual dates or recorded hours. Change its status first.");
        if (phase.TaskStatus is WBSDefaults.TASK_STATUS_ON_HOLD or WBSDefaults.TASK_STATUS_CANCELLED &&
            string.IsNullOrWhiteSpace(phase.Remark))
            errors.Add("Add a remark explaining why this phase is on hold or cancelled.");
        // New cancelled phases have no saved dates to retain; validate their entered schedule too.
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED)
        {
            if (phase.PlanEndDate < phase.PlanStartDate)
                errors.Add("Planned end date must be on or after the start date.");
            if (phase.ActualEndDate.HasValue && !phase.ActualStartDate.HasValue)
                errors.Add("An actual end date requires an actual start date.");
            else if (phase.ActualEndDate < phase.ActualStartDate)
                errors.Add("Actual end date must be on or after the start date.");
        }
        return errors;
    }
}
