using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private WBSGridRowDTO? editingRow;
    private WBSGridRowDTO? originalSnapshot;
    private WBSGridRowDTO? editDraft;
    private List<WBSStaffOptionDTO> staffOptions = [];
    private bool isStartingEdit;
    private bool isSavingRow;
    private bool taskNameInvalid;
    private bool focusTaskName;
    private ElementReference taskNameInput;

    private async Task FocusTaskNameAsync()
    {
        if (!focusTaskName || isSavingRow || editDraft == null || !taskPermissions.Edit || editingRow?.Access.CanRenameTask != true) return;
        focusTaskName = false;
        try { await taskNameInput.FocusAsync(); }
        catch (JSDisconnectedException) { }
    }
    private sealed record RowEditError(string Message, int? PhaseId = null, string? PhaseName = null, string? Property = null);
    private List<RowEditError> editErrors = [];
    private readonly HashSet<int> newPhaseIds = [];
    private readonly HashSet<int> removedPhaseIds = [];
    private int RemainingPhaseCount => editDraft?.Phases.Count(phase =>
        phase.ProjectPhaseId is int id && !removedPhaseIds.Contains(id) &&
        (phase.HasTaskDetail || newPhaseIds.Contains(id))) ?? 0;
    private bool HasPendingEdit => isStartingEdit || editingRow != null;
    private string ActionsColumnWidth
    {
        get
        {
            var buttons = 1; // Profile is available to every user of this project grid.
            if (HasPendingEdit) buttons += 2;
            else if (selectedPhases.Any())
            {
                if (taskPermissions.Edit) buttons++;
                if (taskPermissions.Delete) buttons++;
            }
            return $"{20 + 36 * buttons}px";
        }
    }
    private bool IsEditUnavailable => HasPendingGridOperation || taskProfileOpen || isLoading || isExportInProgress || filterDebounceCts != null;

    private bool CanEditPhase(WBSGridRowDTO row, int index) => taskPermissions.Edit && index >= 0 && index < row.Phases.Count &&
        row.Phases[index].ProjectPhaseId is int id && row.Access.EditablePhaseIds.Contains(id);
    private bool CanRemovePhase(WBSGridRowDTO row, int index) => taskPermissions.Delete && index >= 0 && index < row.Phases.Count &&
        row.Phases[index].ProjectPhaseId is int id && row.Access.RemovablePhaseIds.Contains(id);
    private bool CanAddPhase(WBSGridRowDTO row) => taskPermissions.Edit && row.Access.CanAddPhase;
    private bool CanEditTaskRow(WBSGridRowDTO row) => taskPermissions.Edit && (row.Access.CanAddPhase ||
        row.Phases.Where((p, i) => i < allWBSPhases.Count && allWBSPhases[i].Status)
            .Any(p => p.ProjectPhaseId is int id && row.Access.EditablePhaseIds.Contains(id)));
    private bool CanDeleteTaskRow(WBSGridRowDTO row) => taskPermissions.Delete && row.Access.CanDeleteTask;
    private void NotifyTaskOwnershipDenied() => NotifyTaskMessage(NotificationSeverity.Warning, "Read-only task phase",
        "You can only change phases currently assigned to you. A shared task can only be removed when all its phases are assigned to you.", 5000);

    private async Task<bool> RefreshRowAccessAsync(WBSGridRowDTO row)
    {
        var accessProject = projectId;
        WBSRowAccessDTO access;
        try { access = await TaskAuthorization.GetRowAccessAsync(accessProject, row.TaskId); }
        catch (Exception ex)
        {
            row.Access = WBSRowAccessDTO.None;
            SetTaskReadFailure(ex, "Task access");
            ExportLogger?.LogWarning(ex, "Task ownership could not be verified for {ProjectId}", accessProject);
            NotifyTaskMessage(NotificationSeverity.Warning, "Task access unavailable", ProjectLens.Services.UiFailure.Read(ex, "Task access"), 5000);
            return false;
        }
        if (projectId != accessProject || allWBSTasks?.Contains(row) != true) return false;
        row.Access = access;
        return true;
    }

    private bool CanSaveDraft
    {
        get
        {
            if (originalSnapshot == null || editDraft == null) return false;
            try
            {
                var request = WBSRowEditing.CreateRequest(projectId, originalSnapshot, editDraft, newPhaseIds, removedPhaseIds);
                return editingRow != null && (request.TaskName == null || taskPermissions.Edit && editingRow.Access.CanRenameTask) && request.Phases.All(p => p.IsRemoved
                    ? taskPermissions.Delete && editingRow.Access.RemovablePhaseIds.Contains(p.ProjectPhaseId)
                    : taskPermissions.Edit && (p.IsNew ? editingRow.Access.CanAddPhase : editingRow.Access.EditablePhaseIds.Contains(p.ProjectPhaseId)));
            }
            catch (InvalidOperationException) { return true; } // Save presents existing validation messages.
        }
    }

    private void ShowActionTooltip(ElementReference element, string text) =>
        TooltipService?.Open(element, text, new TooltipOptions
        {
            Position = TooltipPosition.Bottom,
            Style = "background-color: #1F2937; color: #ffffff; font-size: 11px;",
            Duration = null
        });

    private void CloseActionTooltip() => TooltipService?.Close();

    private void OnPhaseDatesOrStatusChanged(WBSTaskDetailDTO phase)
    {
        if (isSavingRow || editDraft == null || !editDraft.Phases.Contains(phase) ||
            phase.ProjectPhaseId is not int phaseId || removedPhaseIds.Contains(phaseId)) return;
        var metadata = allWBSPhases.Single(p => p.ProjectPhaseId == phaseId);
        static bool IsCompletionField(string? property) => property is nameof(WBSTaskDetailDTO.ActualStartDate) or
            nameof(WBSTaskDetailDTO.ActualEndDate) or nameof(WBSTaskDetailDTO.TaskStatus) or
            nameof(WBSTaskDetailDTO.PlanManHour) or nameof(WBSTaskDetailDTO.ActualManHour);
        var cancelled = phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED;
        editErrors.RemoveAll(error => error.PhaseId == phaseId && (cancelled || IsCompletionField(error.Property)));
        if (cancelled) { CloseActionTooltip(); return; }
        editErrors.AddRange((taskPermissions.PlanningOnly ? WBSRowEditing.ValidatePlanningFields(WBSRowEditing.ReadValues(phase), []) : WBSRowEditing.ValidateFields(WBSRowEditing.ReadValues(phase), []))
            .Where(issue => IsCompletionField(issue.Property))
            .Select(issue => new RowEditError(issue.Message, phaseId, metadata.Name, issue.Property)));
    }

    private async Task LocateField(int phaseId, string property)
    {
        if (isSavingRow || editDraft == null || JSRuntime == null ||
            !editErrors.Any(error => error.PhaseId == phaseId && error.Property == property)) return;
        CloseActionTooltip();
        try
        {
            var focused = await JSRuntime.InvokeAsync<bool>("projectLensUi.focusWbsEditor", WBSCellEditor.FocusTargetId(phaseId, property));
            if (!focused)
                NotifyTaskMessage(NotificationSeverity.Info, "Field unavailable", "The editor is no longer visible. Save again to refresh the field warnings.", 3000);
        }
        catch (JSDisconnectedException) { }
    }

    private static bool IsEditableColumn(GridColumn column) =>
        column.Col_Mode == GridColumnMode.Custom || column.Property is
            nameof(WBSTaskDetailDTO.TaskStatus) or nameof(WBSTaskDetailDTO.AssigneeName) or
            nameof(WBSTaskDetailDTO.InternalReviewerName) or nameof(WBSTaskDetailDTO.PlanStartDate) or
            nameof(WBSTaskDetailDTO.PlanEndDate) or nameof(WBSTaskDetailDTO.ActualStartDate) or
            nameof(WBSTaskDetailDTO.ActualEndDate) or nameof(WBSTaskDetailDTO.PlanManHour) or
            nameof(WBSTaskDetailDTO.ActualManHour) or nameof(WBSTaskDetailDTO.Remark);

    private bool CanEditCell(WBSGridRowDTO row, int index, GridColumn column) =>
        IsAtlasPhaseVisible(row, index) &&
        (!taskPermissions.PlanningOnly || column.Property is not (nameof(WBSTaskDetailDTO.TaskStatus) or nameof(WBSTaskDetailDTO.ActualStartDate) or nameof(WBSTaskDetailDTO.ActualEndDate) or nameof(WBSTaskDetailDTO.ActualManHour))) &&
        taskPermissions.Edit && ReferenceEquals(row, editingRow) && editDraft != null && index >= 0 && index < editDraft.Phases.Count &&
        (CanEditPhase(row, index) || (IsPendingPhase(row, index) && CanAddPhase(row))) &&
        !IsPendingPhaseRemoval(row, index) &&
        (editDraft.Phases[index].HasTaskDetail || IsPendingPhase(row, index)) && IsEditableColumn(column);

    private bool IsPendingPhase(WBSGridRowDTO row, int index) =>
        ReferenceEquals(row, editingRow) && index >= 0 && index < row.Phases.Count &&
        row.Phases[index].ProjectPhaseId is int id && newPhaseIds.Contains(id);

    private bool IsPendingPhaseRemoval(WBSGridRowDTO row, int index) =>
        ReferenceEquals(row, editingRow) && index >= 0 && index < row.Phases.Count &&
        row.Phases[index].ProjectPhaseId is int id && removedPhaseIds.Contains(id);

    private async Task RemovePhase(WBSGridRowDTO row, int index)
    {
        if (IsRemovingRow || isSavingRow || index < 0 || index >= row.Phases.Count || index >= allWBSPhases.Count ||
            !allWBSPhases[index].Status || !row.Phases[index].HasTaskDetail ||
            row.Phases[index].ProjectPhaseId is not int phaseId || phaseId <= 0) return;
        if (!await CheckTaskPermissionAsync(projectId, "tasks.delete")) return;
        if (!await RefreshRowAccessAsync(row)) return;
        if (!CanRemovePhase(row, index)) { NotifyTaskOwnershipDenied(); return; }
        if (!ReferenceEquals(row, editingRow)) await StartRowEditAsync(row, true, phaseId);
        if (!ReferenceEquals(row, editingRow) || editDraft == null || removedPhaseIds.Contains(phaseId)) return;
        CloseActionTooltip();
        if (RemainingPhaseCount <= 1) { NotifyKeepOnePhase(); return; }
        removedPhaseIds.Add(phaseId);
        editErrors.Clear();
    }

    private void UndoRemovePhase(WBSGridRowDTO row, int index)
    {
        if (isSavingRow || !IsPendingPhaseRemoval(row, index)) return;
        CloseActionTooltip();
        removedPhaseIds.Remove(row.Phases[index].ProjectPhaseId!.Value);
        editErrors.Clear();
    }

    private void NotifyKeepOnePhase() => NotifyTaskMessage(NotificationSeverity.Info, "Keep one phase",
        "Keep at least one phase for this task. Add a replacement phase first, or use Remove task.", 4000);

    private async Task AddPhase(WBSGridRowDTO row, int index)
    {
        if (isSavingRow || index < 0 || index >= row.Phases.Count || index >= allWBSPhases.Count ||
            !allWBSPhases[index].Status || row.Phases[index].HasTaskDetail ||
            row.Phases[index].ProjectPhaseId is not int phaseId || phaseId <= 0) return;
        if (!await CheckTaskPermissionAsync(projectId, "tasks.edit")) return;
        if (!await RefreshRowAccessAsync(row)) return;
        if (!CanAddPhase(row)) { NotifyTaskOwnershipDenied(); return; }
        if (!ReferenceEquals(row, editingRow)) await EditRow(row);
        if (!ReferenceEquals(row, editingRow) || editDraft == null || !newPhaseIds.Add(phaseId)) return;
        CloseActionTooltip();
        editErrors.Clear();
        editDraft.Phases[index].TaskStatus = WBSDefaults.TASK_STATUS_NOT_STARTED;
        editDraft.Phases[index].TaskName = row.Phases.FirstOrDefault(p => p.HasTaskDetail)?.TaskName;
    }

    private void RemoveNewPhase(WBSGridRowDTO row, int index)
    {
        if (isSavingRow || !IsPendingPhase(row, index) || editDraft == null || originalSnapshot == null) return;
        CloseActionTooltip();
        if (RemainingPhaseCount <= 1) { NotifyKeepOnePhase(); return; }
        newPhaseIds.Remove(row.Phases[index].ProjectPhaseId!.Value);
        editDraft.Phases[index] = originalSnapshot.Phases[index].Clone();
        editErrors.Clear();
    }

    private static GridColumn HiddenFieldColumn(WBSPhaseCustomColumnDto field) => new()
    {
        Col_Mode = GridColumnMode.Custom, CustomFieldId = field.Id,
        Property = GridColumn.CustomFieldPropertyPrefix + field.Id, Title = field.FieldName
    };

    private Task EditRow(WBSGridRowDTO row) => StartRowEditAsync(row);

    private async Task StartRowEditAsync(WBSGridRowDTO row, bool forRemoval = false, int? removalPhaseId = null)
    {
        if (IsEditUnavailable || wbsGrid == null || allWBSTasks?.Contains(row) != true) return;
        CloseActionTooltip();
        isStartingEdit = true;
        editErrors.Clear();
        CancelPendingFilterReload();
        var editProjectId = projectId;
        try
        {
            if (!await CheckTaskPermissionAsync(editProjectId, forRemoval ? "tasks.delete" : "tasks.edit")) return;
            if (projectId != editProjectId || !await RefreshRowAccessAsync(row)) return;
            if (forRemoval ? !row.Access.RemovablePhaseIds.Contains(removalPhaseId.GetValueOrDefault()) : !CanEditTaskRow(row))
            { NotifyTaskOwnershipDenied(); return; }
            var options = taskPermissions.Edit ? await IWBSService.GetWBSStaffOptionsAsync(editProjectId) : [];
            if (projectId != editProjectId || allWBSTasks?.Contains(row) != true) return;
            staffOptions = options;
            originalSnapshot = row.Clone();
            editDraft = row.Clone();
            editingRow = row;
            await wbsGrid.EditRow(row);
        }
        catch (Exception ex)
        {
            ClearEditState();
            ExportLogger?.LogWarning(ex, "Task edit could not start for {ProjectId}", projectId);
            editErrors = [new(ProjectLens.Services.UiFailure.Read(ex, "Task editor"))];
        }
        finally { isStartingEdit = false; }
    }

    private async Task SaveRow(WBSGridRowDTO row)
    {
        if (!ReferenceEquals(row, editingRow) || editDraft == null || originalSnapshot == null || isSavingRow) return;
        CloseActionTooltip();
        editErrors.Clear();
        WBSRowUpdateRequestDTO request;
        try { request = WBSRowEditing.CreateRequest(projectId, originalSnapshot, editDraft, newPhaseIds, removedPhaseIds); }
        catch (InvalidOperationException ex) { editErrors = [new(ex.Message)]; return; }
        if (request.TaskName != null && !await CheckTaskPermissionAsync(projectId, "tasks.edit")) return;
        if (request.Phases.Any(p => !p.IsRemoved) && !await CheckTaskPermissionAsync(projectId, "tasks.edit")) return;
        if (request.Phases.Any(p => p.IsRemoved) && !await CheckTaskPermissionAsync(projectId, "tasks.delete")) return;
        foreach (var phase in request.Phases.Where(phase => !phase.IsRemoved))
        {
            var metadata = allWBSPhases.FirstOrDefault(p => p.ProjectPhaseId == phase.ProjectPhaseId);
            if (metadata is null) { editErrors.Add(new("The phase configuration changed. Keep a copy of your edits, then refresh the grid.")); return; }
            editErrors.AddRange((taskPermissions.PlanningOnly ? WBSRowEditing.ValidatePlanningFields(phase.Values, metadata.CustomColumns, phase.IsNew) : WBSRowEditing.ValidateFields(phase.Values, metadata.CustomColumns, phase.IsNew))
                .Select(issue => new RowEditError(issue.Message, phase.ProjectPhaseId, metadata.Name, issue.Property)));
        }
        if (editErrors.Count > 0) return;
        if (request.Phases.Count == 0 && request.TaskName == null) { CancelEdit(row); return; }
        try { await wbsGrid.UpdateRow(row); }
        catch (Exception ex)
        {
            ExportLogger?.LogError(ex, "Task grid update failed for {ProjectId}", projectId);
            editErrors = [new(ProjectLens.Services.UiFailure.Save(ex, "task"))];
        }
    }

    private async Task OnUpdateRow(WBSGridRowDTO row)
    {
        if (!ReferenceEquals(row, editingRow) || editDraft == null || originalSnapshot == null || isSavingRow) return;
        isSavingRow = true;
        try
        {
            var request = WBSRowEditing.CreateRequest(projectId, originalSnapshot, editDraft, newPhaseIds, removedPhaseIds);
            var result = await IWBSService.UpdateWBSRowAsync(request);
            InvalidateFilteredExport();
            var savedPhaseIds = request.Phases.Where(p => !p.IsRemoved).Select(p => p.ProjectPhaseId).ToHashSet();
            foreach (var phase in editDraft.Phases.Where(p => p.ProjectPhaseId.HasValue && savedPhaseIds.Contains(p.ProjectPhaseId.Value)))
            {
                phase.TaskDetialId = result.TaskDetailIds[phase.ProjectPhaseId!.Value];
                var savedValues = request.Phases.Single(p => p.ProjectPhaseId == phase.ProjectPhaseId).Values;
                var originalPhase = originalSnapshot.Phases.Single(p => p.ProjectPhaseId == phase.ProjectPhaseId);
                phase.AssigneeId = savedValues.AssigneeId;
                phase.InternalReviewerId = savedValues.InternalReviewerId;
                phase.PlanStartDate = savedValues.PlanStartDate;
                phase.PlanEndDate = savedValues.PlanEndDate;
                if (phase.AssigneeId != originalPhase.AssigneeId)
                {
                    var assignee = staffOptions.FirstOrDefault(s => s.Id == phase.AssigneeId);
                    phase.AssigneeName = assignee?.Name;
                    phase.AssigneePhoto = assignee?.PhotoUrl;
                }
                if (phase.InternalReviewerId.GetValueOrDefault() != originalPhase.InternalReviewerId.GetValueOrDefault())
                {
                    var reviewer = staffOptions.FirstOrDefault(s => s.Id == phase.InternalReviewerId);
                    phase.InternalReviewerName = reviewer?.Name ?? "";
                    phase.InternalReviewerPhoto = reviewer?.PhotoUrl ?? "";
                }
                foreach (var field in phase.CustomColumns ?? [])
                    if ((field.ShowInGrid || newPhaseIds.Contains(phase.ProjectPhaseId.Value)) && WBSRowEditing.TryNormalize(field.DataType, field.Value, out var value)) field.Value = value;
            }
            for (var index = 0; index < editDraft.Phases.Count; index++)
            {
                var phase = editDraft.Phases[index];
                if (phase.ProjectPhaseId is int id && result.RemovedPhaseIds.Contains(id))
                    editDraft.Phases[index] = EmptyPhase(phase);
            }
            row.Phases = editDraft.Phases.Select(p => p.Clone()).ToList();
            if (request.TaskName != null)
            {
                row.TaskName = request.TaskName;
                foreach (var phase in row.Phases) phase.TaskName = request.TaskName;
            }
            UpdateSavedProgress(row);
            ClearEditState();
            NotifyTaskMessage(NotificationSeverity.Success, "Row saved", "The task phase changes were saved.", 3000);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (await CheckTaskPermissionAsync(projectId, "tasks.view"))
            {
                await RefreshRowAccessAsync(row);
                editErrors = [new(ex.Message)];
                await RestoreRowEditAfterFailure(row);
            }
        }
        catch (ProjectLens.Shared.Constants.WBSRowEditing.DuplicateTaskNameException ex)
        {
            taskNameInvalid = true;
            focusTaskName = true;
            editErrors = [new(ex.Message)];
            await RestoreRowEditAfterFailure(row);
        }
        catch (WBSRowEditing.LinkedExternalReviewsException ex)
        {
            editErrors = [new(ex.Message + " Undo the removal to save your other changes.")];
            await RestoreRowEditAfterFailure(row);
        }
        catch (CustomFieldTypes.ValidationException ex)
        {
            editErrors = [new(ex.Message)];
            await RestoreRowEditAfterFailure(row);
        }
        catch (Exception ex)
        {
            ExportLogger?.LogError(ex, "Task row save failed for {ProjectId}", projectId);
            editErrors = [new(ProjectLens.Services.UiFailure.Save(ex, "task"))];
            // Radzen removes edit mode before raising RowUpdate. Restore it on failure.
            await RestoreRowEditAfterFailure(row);
        }
        finally { isSavingRow = false; }
        if (taskPermissions.View && !HasPendingEdit)
        {
            try { await wbsGrid.Reload(); }
            catch (Exception ex)
            {
                ExportLogger?.LogWarning(ex, "Task row was saved but refresh failed for {ProjectId}", projectId);
                NotifyTaskMessage(NotificationSeverity.Warning, "Row saved; refresh failed", "Your changes were saved. Refresh the grid to reload the latest data.", 5000);
            }
        }
    }

    private async Task RestoreRowEditAfterFailure(WBSGridRowDTO row)
    {
        try { if (wbsGrid is not null) await wbsGrid.EditRow(row); }
        catch (Exception ex)
        {
            ExportLogger?.LogWarning(ex, "Task draft could not be restored to the grid editor");
            NotifyTaskMessage(NotificationSeverity.Warning, "Editor unavailable", "Keep a copy of your changes, then refresh the grid and check the saved values.", 6000);
        }
    }

    private void CancelEdit(WBSGridRowDTO row)
    {
        if (!ReferenceEquals(row, editingRow) || isSavingRow) return;
        CloseActionTooltip();
        wbsGrid.CancelEditRow(row);
        ClearEditState();
    }

    private static WBSTaskDetailDTO EmptyPhase(WBSTaskDetailDTO phase) => new()
    {
        TaskId = phase.TaskId, ProjectPhaseId = phase.ProjectPhaseId, ProjectPhaseMasterId = phase.ProjectPhaseMasterId,
        TaskStatus = null,
        CustomColumns = phase.CustomColumns?.Select(field =>
        {
            var empty = field.Clone();
            empty.Value = string.Empty;
            return empty;
        }).ToList()
    };

    private void ClearEditState()
    {
        taskNameInvalid = false;
        focusTaskName = false;
        editingRow = null;
        originalSnapshot = null;
        editDraft = null;
        staffOptions = [];
        newPhaseIds.Clear();
        removedPhaseIds.Clear();
        editErrors.Clear();
    }

    private bool BlockPendingEdit()
    {
        if (taskProfileOpen)
        {
            NotifyTaskMessage(NotificationSeverity.Info, "Task profile open", "Close the task profile before changing the grid.", 3000);
            return true;
        }
        if (isLocatingTask)
        {
            NotifyTaskMessage(NotificationSeverity.Info, "Locating task", "Wait for Locate to finish before continuing.", 3000);
            return true;
        }
        if (IsRemovingRow)
        {
            NotifyTaskMessage(NotificationSeverity.Info, "Task removal in progress", "Finish removing the task before continuing.", 3000);
            return true;
        }
        if (!HasPendingEdit) return false;
        NotifyTaskMessage(NotificationSeverity.Info, "Row is being edited", "Save or Cancel the row before continuing.", 3000);
        return true;
    }

    private Task OnBeforeInternalNavigation(LocationChangingContext context)
    {
        if (taskPermissions.View && BlockPendingEdit()) context.PreventNavigation();
        return Task.CompletedTask;
    }

    private void CancelPendingFilterReload()
    {
        lock (filterDebounceLock)
        {
            filterDebounceCts?.Cancel();
            filterDebounceCts?.Dispose();
            filterDebounceCts = null;
        }
    }
}
