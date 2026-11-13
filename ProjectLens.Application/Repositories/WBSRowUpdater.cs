using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Repositories;

// Validate the complete row before changing any tracked entity.
public static class WBSRowUpdater
{
    public static List<TaskCustomValue> Apply(WBSRowUpdateRequestDTO request,
        List<TaskDetail> details, List<ProjectPhaseCustomField> fields,
        List<TaskCustomValue> customValues, HashSet<int> staffIds, HashSet<int> eligibleStaffIds,
        HashSet<int> currentProjectMemberIds,
        IReadOnlyList<ProjectPhase>? projectPhases = null, IReadOnlyDictionary<int, int>? attemptedCreationIds = null,
        IReadOnlyDictionary<int, int>? attemptedRemovalIds = null,
        List<TaskDetail>? removedDetails = null, List<TaskCustomValue>? removedCustomValues = null, bool planningOnly = false)
    {
        if (request.ProjectId <= 0 || request.TaskId <= 0 || request.Phases.Count == 0 ||
            request.Phases.Any(p => p.ProjectPhaseId <= 0 || (p.IsNew && p.IsRemoved) ||
                (p.IsNew ? p.TaskDetailId.HasValue : p.TaskDetailId.GetValueOrDefault() <= 0)) ||
            request.Phases.Where(p => !p.IsNew).Select(p => p.TaskDetailId).Distinct().Count() != request.Phases.Count(p => !p.IsNew) ||
            request.Phases.Select(p => p.ProjectPhaseId).Distinct().Count() != request.Phases.Count)
            throw new InvalidOperationException("The row update has invalid task or phase identifiers.");
        if (request.Phases.Any(p => p.IsRemoved) && (removedDetails == null || removedCustomValues == null))
            throw new InvalidOperationException("Phase removals require both detail and custom-value deletion tracking.");
        if (!details.Any(d => d.TaskId == request.TaskId && d.ProjectPhase.ProjectId == request.ProjectId))
            throw new InvalidOperationException("The task no longer belongs to this project. Cancel editing and refresh the grid.");
        if (details.GroupBy(d => d.ProjectPhaseId).Any(g => g.Count() > 1) ||
            customValues.GroupBy(v => (v.TaskId, v.CustomFieldId)).Any(g => g.Count() > 1))
            throw new InvalidOperationException("Duplicate phase records or custom values must be resolved before editing.");

        var changes = new List<(TaskDetail Detail, WBSPhaseValuesDTO Values, bool Insert)>();
        var removals = new List<(TaskDetail Detail, HashSet<int> FieldIds)>();
        foreach (var phase in request.Phases)
        {
            var configuredPhase = projectPhases?.SingleOrDefault(p => p.Id == phase.ProjectPhaseId && p.ProjectId == request.ProjectId);
            if (phase.IsNew && configuredPhase == null)
                throw new InvalidOperationException("The phase is no longer configured for this project. Cancel editing and refresh the grid.");
            var detail = details.SingleOrDefault(d => d.TaskId == request.TaskId &&
                d.ProjectPhaseId == phase.ProjectPhaseId && d.ProjectPhase.ProjectId == request.ProjectId);
            if (phase.IsRemoved)
            {
                // All definitions, including hidden fields, belong to the deletion snapshot.
                var removalFieldIds = fields.Where(f => f.ProjectPhaseId == phase.ProjectPhaseId).Select(f => f.Id).ToHashSet();
                if (!removalFieldIds.SetEquals(phase.Original.CustomValues.Keys))
                    throw new InvalidOperationException("The custom field definitions changed. Cancel editing and refresh the grid.");
                var storedRemovalValues = removalFieldIds.ToDictionary(id => id, id => (string?)(customValues
                    .SingleOrDefault(v => v.TaskId == request.TaskId && v.CustomFieldId == id)?.Value ?? ""));
                if (detail == null)
                {
                    // An absent phase is accepted only when this invocation already deleted its exact detail.
                    // A newly created replacement is never selected for deletion by a retry.
                    if (configuredPhase == null || attemptedRemovalIds?.GetValueOrDefault(phase.ProjectPhaseId) != phase.TaskDetailId ||
                        customValues.Any(v => v.TaskId == request.TaskId && removalFieldIds.Contains(v.CustomFieldId)))
                        throw new InvalidOperationException("The task phase changed or was removed by another save. Cancel editing and refresh the grid.");
                    continue;
                }
                if (detail.Id != phase.TaskDetailId)
                    throw new InvalidOperationException("The task phase no longer belongs to this project. Cancel editing and refresh the grid.");
                if (!WBSRowEditing.ValuesEqual(ReadStoredValues(detail, storedRemovalValues), phase.Original))
                    throw new InvalidOperationException("This phase was changed by another user. Cancel editing and refresh the grid before removing it.");
                removals.Add((detail, removalFieldIds));
                continue;
            }
            var insert = phase.IsNew && detail == null;
            var replay = phase.IsNew && detail != null && attemptedCreationIds?.GetValueOrDefault(phase.ProjectPhaseId) == detail.Id;
            if (phase.IsNew && detail != null && !replay)
                throw new InvalidOperationException("This task phase was already added by another save. Cancel editing and refresh the grid.");
            if (!phase.IsNew && (detail == null || detail.Id != phase.TaskDetailId))
                throw new InvalidOperationException("The task phase no longer belongs to this project. Cancel editing and refresh the grid.");
            var definitions = fields.Where(f => f.ProjectPhaseId == phase.ProjectPhaseId && (phase.IsNew || f.ShowInGrid))
                .Select(f => new WBSPhaseCustomColumnDto
                {
                    Id = f.Id, FieldName = f.FieldName, DataType = f.DataType,
                    ShowInGrid = f.ShowInGrid, IsRequired = f.IsRequired
                }).ToList();
            var fieldIds = definitions.Select(f => f.Id).ToHashSet();
            if (!fieldIds.SetEquals(phase.Values.CustomValues.Keys) || !fieldIds.SetEquals(phase.Original.CustomValues.Keys))
                throw new InvalidOperationException("The custom field definitions changed. Cancel editing and refresh the grid.");
            if (!phase.IsNew)
                WBSRowEditing.RetainCancelledPlannedDates(phase.Values, new()
                {
                    PlanStartDate = detail!.PlanStartDate, PlanEndDate = detail.PlanEndDate
                });
            var errors = planningOnly
                ? WBSRowEditing.ValidatePlanningFields(phase.Values, definitions, phase.IsNew).Select(issue => issue.Message).ToList()
                : WBSRowEditing.Validate(phase.Values, definitions, phase.IsNew);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
            // Compare against the stored assignments so unrelated edits preserve them.
            if (phase.Values.AssigneeId is int assigneeId && detail?.StaffId != assigneeId)
                ValidateAssignment(assigneeId, "assignee", staffIds, eligibleStaffIds, currentProjectMemberIds);
            var reviewerId = phase.Values.InternalReviewerId.GetValueOrDefault();
            if (reviewerId > 0 && detail?.InternalReviewerId != reviewerId)
                ValidateAssignment(reviewerId, "internal reviewer", staffIds, eligibleStaffIds, currentProjectMemberIds);

            // Normalize only the desired snapshot; the original preserves the exact loaded values.
            foreach (var field in definitions)
            {
                WBSRowEditing.TryNormalize(field.DataType, phase.Values.CustomValues[field.Id], out var value);
                phase.Values.CustomValues[field.Id] = value;
            }
            var storedCustom = definitions.ToDictionary(f => f.Id, f => (string?)(customValues
                .SingleOrDefault(v => v.TaskId == request.TaskId && v.CustomFieldId == f.Id)?.Value ?? ""));
            if (insert)
            {
                if (storedCustom.Any(kv => (kv.Value ?? "") != (phase.Original.CustomValues[kv.Key] ?? "")))
                    throw new InvalidOperationException("The phase's custom values changed. Cancel editing and refresh the grid.");
                detail = new TaskDetail { TaskId = request.TaskId, ProjectPhaseId = phase.ProjectPhaseId, ProjectPhase = configuredPhase! };
            }
            else
            {
                var current = ReadStoredValues(detail!, storedCustom);
                if (replay ? !WBSRowEditing.ValuesEqual(current, phase.Values) :
                    !WBSRowEditing.ValuesEqual(current, phase.Original) && !WBSRowEditing.ValuesEqual(current, phase.Values))
                    throw new InvalidOperationException("This row was changed by another user. Cancel editing and refresh the grid before saving.");
            }
            changes.Add((detail!, phase.Values, insert));
        }

        if (details.Count(d => d.TaskId == request.TaskId && d.ProjectPhase.ProjectId == request.ProjectId) - removals.Count + changes.Count(c => c.Insert) < 1)
            throw new InvalidOperationException("Keep at least one phase for this task. Add a replacement phase or use Remove task.");

        var added = new List<TaskCustomValue>();
        foreach (var (detail, fieldIds) in removals)
        {
            removedDetails!.Add(detail);
            details.Remove(detail);
            var phaseValues = customValues.Where(v => v.TaskId == request.TaskId && fieldIds.Contains(v.CustomFieldId)).ToList();
            removedCustomValues!.AddRange(phaseValues);
            foreach (var value in phaseValues) customValues.Remove(value);
        }
        foreach (var (detail, values, insert) in changes)
        {
            if (insert) details.Add(detail);
            detail.StaffId = values.AssigneeId;
            detail.InternalReviewerId = values.InternalReviewerId.GetValueOrDefault();
            detail.PlanStartDate = values.PlanStartDate!.Value;
            detail.PlanEndDate = values.PlanEndDate!.Value;
            detail.ActualStartDate = values.ActualStartDate;
            detail.ActualEndDate = values.ActualEndDate;
            detail.ManHours = values.PlanManHour;
            detail.ActualManHours = values.ActualManHour;
            detail.TaskStatus = values.TaskStatus!.Value;
            detail.Remark = values.Remark;
            foreach (var (fieldId, value) in values.CustomValues)
            {
                var existing = customValues.SingleOrDefault(v => v.TaskId == request.TaskId && v.CustomFieldId == fieldId);
                if (existing != null) existing.Value = value ?? "";
                else if (!string.IsNullOrEmpty(value))
                    added.Add(new() { TaskId = request.TaskId, CustomFieldId = fieldId, Value = value });
            }
        }
        return added;
    }

    private static void ValidateAssignment(int staffId, string role, HashSet<int> staffIds,
        HashSet<int> eligibleStaffIds, HashSet<int> currentProjectMemberIds)
    {
        if (!staffIds.Contains(staffId))
            throw new InvalidOperationException($"The selected {role} no longer exists. Cancel editing and refresh the grid.");
        if (!eligibleStaffIds.Contains(staffId))
            throw new InvalidOperationException($"Administrator accounts cannot be selected as {role}s. Cancel editing and refresh the grid.");
        if (!currentProjectMemberIds.Contains(staffId))
            throw new InvalidOperationException($"The selected {role} must be a current project member. Reopen the row to refresh the choices.");
    }

    private static WBSPhaseValuesDTO ReadStoredValues(TaskDetail detail, Dictionary<int, string?> customValues) => new()
    {
        AssigneeId = detail.StaffId, InternalReviewerId = detail.InternalReviewerId,
        PlanStartDate = detail.PlanStartDate, PlanEndDate = detail.PlanEndDate,
        ActualStartDate = detail.ActualStartDate, ActualEndDate = detail.ActualEndDate,
        PlanManHour = detail.ManHours, ActualManHour = detail.ActualManHours,
        TaskStatus = detail.TaskStatus, Remark = detail.Remark, CustomValues = customValues
    };
}
