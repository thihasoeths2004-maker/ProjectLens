using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Repositories;

internal static class TaskMutationGuard
{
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
