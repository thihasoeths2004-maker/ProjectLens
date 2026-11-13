using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Repositories;

internal static class TaskMutationGuard
{
    // Run after authorization, inside the same serializable transaction as the deletion.
    internal static async Task EnsureNoLinkedReviewsAsync(ApplicationDbContext db, int[] detailIds, bool wholeTask = false)
    {
        if (detailIds.Length > 0 && await db.ExternalReviews.AnyAsync(r => detailIds.Contains(r.TaskDetailId)))
            throw new WBSRowEditing.LinkedExternalReviewsException(wholeTask);
    }

    internal static bool IsLinkedReviewConstraintViolation(Exception exception)
    {
        var sql = (exception is DbUpdateException ? exception.InnerException : exception) as SqlException;
        return sql is { Number: 547 } &&
            sql.Message.Contains("FK_ExternalReviews_TaskDetails_TaskDetailId_ProjectPhaseId", StringComparison.Ordinal);
    }

    // The caller holds the project's lifecycle row lock until commit, serializing
    // creation, phase insertion and renaming within that project.
    internal static async Task EnsureUniqueTaskNameAsync(ApplicationDbContext db, int projectId, string name, int? taskId = null)
    {
        var normalized = name.Trim().ToUpperInvariant();
        if (await db.Tasks.AnyAsync(t => (!taskId.HasValue || t.Id != taskId.Value) &&
            t.Name.Trim().ToUpper() == normalized &&
            (t.TaskDetails.Any(d => d.ProjectPhase.ProjectId == projectId) ||
             t.CustomValues.Any(v => v.CustomField.ProjectPhase.ProjectId == projectId))))
            throw new ProjectLens.Shared.Constants.WBSRowEditing.DuplicateTaskNameException();
    }

    internal static UnauthorizedAccessException Denied() => new(
        "You can only change task phases currently assigned to you. Refresh the grid if the assignment changed.");

    // Run after acquiring the transaction-owned task lock and loading the current
    // project details. Serializable reads hold their assignments stable until commit.
    internal static void CheckChanges(TaskMutationScope scope, WBSRowUpdateRequestDTO request,
        IReadOnlyList<TaskDetail> details, IReadOnlyDictionary<int, int> attemptedRemovals,
        IReadOnlyDictionary<int, int?> attemptedRemovalAssignees)
    {
        foreach (var phase in request.Phases)
        {
            if (phase.IsRemoved ? !scope.Delete : !scope.Edit) throw Denied();
            if (phase.IsNew)
            {
                if (!scope.ManageAllTasks) throw Denied();
                continue;
            }
            var current = details.SingleOrDefault(d => d.Id == phase.TaskDetailId &&
                d.TaskId == request.TaskId && d.ProjectPhaseId == phase.ProjectPhaseId && d.ProjectPhase.ProjectId == request.ProjectId);
            if (current != null)
            {
                if (!scope.Owns(current.StaffId)) throw Denied();
            }
            else if (!phase.IsRemoved || attemptedRemovals.GetValueOrDefault(phase.ProjectPhaseId) != phase.TaskDetailId ||
                !attemptedRemovalAssignees.TryGetValue(phase.ProjectPhaseId, out var previousAssignee) || !scope.Owns(previousAssignee))
                throw Denied();
        }
    }
}
