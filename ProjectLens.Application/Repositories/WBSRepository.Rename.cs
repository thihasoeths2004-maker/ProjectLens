using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Repositories;

public partial class WBSRepository
{
    private static async Task RenameTaskAsync(ApplicationDbContext db, WBSRowUpdateRequestDTO request,
        TaskMutationScope scope, IReadOnlyList<TaskDetail> details)
    {
        if (string.IsNullOrWhiteSpace(request.TaskName)) throw new InvalidOperationException("Task name is required.");
        // The caller holds this project's lifecycle lock and loads its persisted phase ownership.
        if (!scope.Edit || details.Count == 0 || details.Any(d => !scope.Owns(d.StaffId))) throw TaskMutationGuard.Denied();
        if (!scope.ManageAllTasks && await db.TaskCustomValues.AnyAsync(v => v.TaskId == request.TaskId &&
            v.CustomField.ProjectPhase.ProjectId == request.ProjectId &&
            !db.TaskDetails.Any(d => d.TaskId == request.TaskId && d.ProjectPhaseId == v.CustomField.ProjectPhaseId)))
            throw TaskMutationGuard.Denied();
        var task = await db.Tasks.SingleAsync(t => t.Id == request.TaskId);
        if (task.Name != request.OriginalTaskName && task.Name != request.TaskName.Trim())
            throw new InvalidOperationException("The task name changed. Cancel editing and refresh before renaming.");
        await TaskMutationGuard.EnsureUniqueTaskNameAsync(db, request.ProjectId, request.TaskName, task.Id);
        task.Name = request.TaskName.Trim();
    }
}
