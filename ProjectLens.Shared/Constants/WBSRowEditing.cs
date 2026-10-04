using System.Globalization;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class WBSRowEditing
{
    public static WBSPhaseValuesDTO ReadValues(WBSTaskDetailDTO phase, bool includeHidden = false) => new()
    {
        AssigneeId = phase.AssigneeId,
        InternalReviewerId = phase.InternalReviewerId.GetValueOrDefault(),
        PlanStartDate = phase.PlanStartDate, PlanEndDate = phase.PlanEndDate,
        ActualStartDate = phase.ActualStartDate, ActualEndDate = phase.ActualEndDate,
        PlanManHour = phase.PlanManHour, TaskStatus = phase.TaskStatus, Remark = phase.Remark,
        CustomValues = (phase.CustomColumns ?? []).Where(c => includeHidden || c.ShowInGrid).ToDictionary(c => c.Id, c => c.Value)
    };

    public static bool ValuesEqual(WBSPhaseValuesDTO a, WBSPhaseValuesDTO b) =>
        a.AssigneeId == b.AssigneeId && a.InternalReviewerId.GetValueOrDefault() == b.InternalReviewerId.GetValueOrDefault() &&
        a.PlanStartDate == b.PlanStartDate && a.PlanEndDate == b.PlanEndDate &&
        a.ActualStartDate == b.ActualStartDate && a.ActualEndDate == b.ActualEndDate &&
        a.PlanManHour == b.PlanManHour && a.TaskStatus == b.TaskStatus && a.Remark == b.Remark &&
        a.CustomValues.Count == b.CustomValues.Count &&
        a.CustomValues.All(kv => b.CustomValues.TryGetValue(kv.Key, out var value) && (kv.Value ?? "") == (value ?? ""));

    public static WBSRowUpdateRequestDTO CreateRequest(int projectId, WBSGridRowDTO original, WBSGridRowDTO draft,
        IReadOnlySet<int>? newPhaseIds = null, IReadOnlySet<int>? removedPhaseIds = null)
    {
        if (original.TaskId != draft.TaskId || original.Phases.Count != draft.Phases.Count)
            throw new InvalidOperationException("The task or phase layout changed. Cancel editing and refresh the grid.");
        var configuredIds = original.Phases.Where(p => p.ProjectPhaseId.HasValue).Select(p => p.ProjectPhaseId!.Value).ToHashSet();
        if (newPhaseIds?.Any(id => !configuredIds.Contains(id)) == true ||
            removedPhaseIds?.Any(id => !configuredIds.Contains(id)) == true)
            throw new InvalidOperationException("The phase layout changed. Cancel editing and refresh the grid.");
        if (newPhaseIds?.Any(id => removedPhaseIds?.Contains(id) == true) == true)
            throw new InvalidOperationException("A phase cannot be added and removed in the same save.");
        var request = new WBSRowUpdateRequestDTO { ProjectId = projectId, TaskId = original.TaskId };
        for (var i = 0; i < original.Phases.Count; i++)
        {
            var before = original.Phases[i];
            var after = draft.Phases[i];
            if (before.TaskDetialId != after.TaskDetialId || before.ProjectPhaseId != after.ProjectPhaseId || before.TaskId != after.TaskId)
                throw new InvalidOperationException("The phase identity changed. Cancel editing and refresh the grid.");
            var isNew = before.ProjectPhaseId.HasValue && newPhaseIds?.Contains(before.ProjectPhaseId.Value) == true;
            var isRemoved = before.ProjectPhaseId.HasValue && removedPhaseIds?.Contains(before.ProjectPhaseId.Value) == true;
            if (isNew && before.HasTaskDetail)
                throw new InvalidOperationException("An existing task phase cannot be added again.");
            if (isRemoved && !before.HasTaskDetail)
                throw new InvalidOperationException("Only an existing task phase can be removed.");
            if (!before.HasTaskDetail && !isNew) continue;
            var baseline = ReadValues(before, isNew || isRemoved);
            // A removal compares the complete loaded snapshot, never unsaved editor changes.
            var values = ReadValues(isRemoved ? before : after, isNew || isRemoved);
            if (!isNew && !isRemoved) RetainCancelledRequiredValues(values, baseline);
            if (isNew || isRemoved || !ValuesEqual(baseline, values))
                request.Phases.Add(new()
                {
                    TaskDetailId = before.TaskDetialId, ProjectPhaseId = before.ProjectPhaseId!.Value,
                    IsNew = isNew, IsRemoved = isRemoved,
                    Original = baseline, Values = values
                });
        }
        if (original.Phases.Count(p => p.HasTaskDetail) + request.Phases.Count(p => p.IsNew) - request.Phases.Count(p => p.IsRemoved) < 1)
            throw new InvalidOperationException("Keep at least one phase for this task. Add a replacement phase or use Remove task.");
        return request;
    }

    public static List<string> Validate(WBSPhaseValuesDTO values, IEnumerable<WBSPhaseCustomColumnDto> fields, bool includeHidden = false) =>
        ValidateFields(values, fields, includeHidden).Select(issue => issue.Message).ToList();

    // Field properties are editor keys, not display labels (which may repeat).
    public sealed record ValidationIssue(string Message, string? Property = null);

    // Cancellation can clear editor values without clearing non-nullable storage fields.
    // New phases have no saved baseline and must supply these values themselves.
    public static void RetainCancelledRequiredValues(WBSPhaseValuesDTO values, WBSPhaseValuesDTO saved)
    {
        if (values.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED) return;
        values.PlanStartDate ??= saved.PlanStartDate;
        values.PlanEndDate ??= saved.PlanEndDate;
        if (values.AssigneeId.GetValueOrDefault() <= 0) values.AssigneeId = saved.AssigneeId;
    }

    public static List<ValidationIssue> ValidateFields(WBSPhaseValuesDTO values, IEnumerable<WBSPhaseCustomColumnDto> fields, bool includeHidden = false)
    {
        var errors = new List<ValidationIssue>();
        if (!values.PlanStartDate.HasValue || !values.PlanEndDate.HasValue)
            errors.Add(new("Planned start and end dates are required.", !values.PlanStartDate.HasValue
                ? nameof(WBSTaskDetailDTO.PlanStartDate) : nameof(WBSTaskDetailDTO.PlanEndDate)));
        if (values.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED)
        {
            if (values.AssigneeId.GetValueOrDefault() <= 0)
                errors.Add(new("Select an assignee.", nameof(WBSTaskDetailDTO.AssigneeName)));
            return errors;
        }
        if (values.PlanEndDate < values.PlanStartDate)
            errors.Add(new("Planned end date must be on or after the start date.", nameof(WBSTaskDetailDTO.PlanEndDate)));
        if (values.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED && !values.ActualStartDate.HasValue)
            errors.Add(new("Actual start date is required when the phase status is Completed.", nameof(WBSTaskDetailDTO.ActualStartDate)));
        else if (values.ActualEndDate.HasValue && !values.ActualStartDate.HasValue)
            errors.Add(new("Actual start date is required when an actual end date is entered.", nameof(WBSTaskDetailDTO.ActualStartDate)));
        else if (values.ActualEndDate < values.ActualStartDate)
            errors.Add(new("Actual end date must be on or after the start date.", nameof(WBSTaskDetailDTO.ActualEndDate)));
        if (values.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED && !values.ActualEndDate.HasValue)
            errors.Add(new("Actual end date is required when the phase status is Completed.", nameof(WBSTaskDetailDTO.ActualEndDate)));
        if (values.AssigneeId.GetValueOrDefault() <= 0) errors.Add(new("Select an assignee.", nameof(WBSTaskDetailDTO.AssigneeName)));
        if (values.InternalReviewerId < 0) errors.Add(new("Select a valid internal reviewer.", nameof(WBSTaskDetailDTO.InternalReviewerName)));
        if (!values.TaskStatus.HasValue || values.TaskStatus > WBSDefaults.TASK_STATUS_CANCELLED)
            errors.Add(new("Select a task status.", nameof(WBSTaskDetailDTO.TaskStatus)));
        if (values.PlanManHour is { } hours && (hours < 0 || hours > 9999999999999999.99m || decimal.Round(hours, 2) != hours))
            errors.Add(new("Planned hours must be nonnegative and have at most two decimal places.", nameof(WBSTaskDetailDTO.PlanManHour)));
        foreach (var field in fields.Where(f => includeHidden || f.ShowInGrid))
        {
            if (!values.CustomValues.TryGetValue(field.Id, out var value))
            {
                errors.Add(new($"The field '{field.FieldName}' changed. Cancel editing and refresh the grid."));
                continue;
            }
            if (field.IsRequired && string.IsNullOrWhiteSpace(value))
                errors.Add(new($"{field.FieldName} is required.", GridColumn.CustomFieldPropertyPrefix + field.Id));
            else if (!TryNormalize(field.DataType, value, out _))
                errors.Add(new($"{field.FieldName} must contain a valid {field.DataType} value.", GridColumn.CustomFieldPropertyPrefix + field.Id));
        }
        return errors;
    }

    public static bool TryNormalize(string dataType, string? value, out string normalized)
    {
        normalized = value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value)) { normalized = string.Empty; return true; }
        switch (dataType.Trim().ToLowerInvariant())
        {
            case "integer": case "int":
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)) return false;
                normalized = integer.ToString(CultureInfo.InvariantCulture); return true;
            case "decimal":
                if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
                normalized = number.ToString(CultureInfo.InvariantCulture); return true;
            case "double": case "float":
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) || !double.IsFinite(real)) return false;
                normalized = real.ToString("R", CultureInfo.InvariantCulture); return true;
            case "datetime":
                if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)) return false;
                normalized = date.ToString("O", CultureInfo.InvariantCulture); return true;
            default: return true;
        }
    }
}
