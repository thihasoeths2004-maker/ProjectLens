using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Repositories;

// Guard the older detail CRUD entry points as well as the WBS row writer.
internal static class TaskDetailMutationWriter
{
    internal static async Task WriteAsync(IDbContextFactory<ApplicationDbContext> factory,
        ITaskAuthorization authorization, TaskDetail? requested, int? deleteId = null)
    {
        var adding = requested != null && requested.Id == 0 && !deleteId.HasValue;
        int? attemptedCreationId = null;
        bool? appendingToExistingTask = null;
        var savedId = 0;
        using var strategyDb = factory.CreateDbContext();
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            using var db = factory.CreateDbContext();
            var id = deleteId ?? requested?.Id ?? 0;
            var identity = adding ? null : await db.TaskDetails.AsNoTracking().Where(d => d.Id == id)
                .Select(d => new { d.TaskId, d.ProjectPhaseId }).SingleOrDefaultAsync();
            if (!adding && identity == null)
            {
                if (deleteId.HasValue) return;
                throw new InvalidOperationException("The task phase no longer exists. Refresh and try again.");
            }
            var taskId = adding ? requested!.TaskId : identity!.TaskId;
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await WBSRowSaveLock.AcquireAsync(db, taskId);
            var phaseId = adding ? requested!.ProjectPhaseId : identity!.ProjectPhaseId;
            var projectId = await db.ProjectPhases.Where(p => p.Id == phaseId).Select(p => (int?)p.ProjectId).SingleOrDefaultAsync()
                ?? throw new InvalidOperationException("The task phase no longer exists.");
            var lifecycle = await TaskLifecycleGuard.LockEditableAsync(db, projectId);
            var scope = await authorization.GetMutationScopeAsync(db, projectId);
            var planningOnly = ProjectLens.Shared.Services.TaskProjectLifecycleRules.IsPreparation(lifecycle.Status, lifecycle.IsActive);
            TaskDetail entity;
            if (adding)
            {
                if (!await db.Tasks.AnyAsync(t => t.Id == taskId)) throw new InvalidOperationException("The task no longer exists.");
                // An ambiguous commit retry can acknowledge only this invocation's
                // exact inserted identity, never append a duplicate phase.
                if (attemptedCreationId is int createdId && await db.TaskDetails.AnyAsync(d => d.Id == createdId && d.TaskId == taskId && d.ProjectPhaseId == phaseId))
                {
                    if (appendingToExistingTask == true ? !scope.Edit || !scope.ManageAllTasks : !scope.Create) throw TaskMutationGuard.Denied();
                    savedId = createdId; await transaction.CommitAsync(); return;
                }
                // A rolled-back attempt cannot carry a creation allowance across
                // another user's intervening insertion into this task.
                appendingToExistingTask = await db.TaskDetails.AnyAsync(d => d.TaskId == taskId);
                if (appendingToExistingTask.Value ? !scope.Edit || !scope.ManageAllTasks : !scope.Create) throw TaskMutationGuard.Denied();
                if (appendingToExistingTask.Value && !await db.TaskDetails.AnyAsync(d => d.TaskId == taskId && d.ProjectPhase.ProjectId == projectId))
                    throw TaskMutationGuard.Denied();
                if (await db.TaskDetails.AnyAsync(d => d.TaskId == taskId && d.ProjectPhaseId == phaseId))
                    throw new InvalidOperationException("This task phase already exists. Refresh and try again.");
                entity = new TaskDetail();
                var taskName = await db.Tasks.Where(t => t.Id == taskId).Select(t => t.Name).SingleAsync();
                await TaskMutationGuard.EnsureUniqueTaskNameAsync(db, projectId, taskName, taskId);
                if (planningOnly) TaskLifecycleGuard.CheckExecution(requested!, null);
                // Scalar values only: caller-supplied navigation graphs cannot update other rows.
                db.Entry(entity).CurrentValues.SetValues(requested!);
                db.TaskDetails.Add(entity);
            }
            else
            {
                entity = await db.TaskDetails.SingleOrDefaultAsync(d => d.Id == id && d.TaskId == taskId && d.ProjectPhaseId == phaseId)
                    ?? throw new InvalidOperationException("The task phase changed. Refresh and try again.");
                if ((deleteId.HasValue ? !scope.Delete : !scope.Edit) || !scope.Owns(entity.StaffId)) throw TaskMutationGuard.Denied();
                if (deleteId.HasValue)
                {
                    await TaskMutationGuard.EnsureNoLinkedReviewsAsync(db, [entity.Id]);
                    if (await db.TaskDetails.CountAsync(d => d.TaskId == taskId && d.ProjectPhase.ProjectId == projectId) <= 1)
                        throw new InvalidOperationException("Keep at least one phase for this task, or use Remove task.");
                    var values = await db.TaskCustomValues.Where(v => v.TaskId == taskId && v.CustomField.ProjectPhaseId == phaseId).ToListAsync();
                    db.TaskCustomValues.RemoveRange(values);
                    db.TaskDetails.Remove(entity);
                }
                else
                {
                    if (requested!.TaskId != taskId || requested.ProjectPhaseId != phaseId) throw TaskMutationGuard.Denied();
                    if (planningOnly) TaskLifecycleGuard.CheckExecution(requested, entity);
                    db.Entry(entity).CurrentValues.SetValues(requested);
                }
            }
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (deleteId.HasValue && TaskMutationGuard.IsLinkedReviewConstraintViolation(ex))
            {
                throw new WBSRowEditing.LinkedExternalReviewsException(wholeTask: false, innerException: ex);
            }
            if (adding) attemptedCreationId = entity.Id;
            await transaction.CommitAsync();
            savedId = entity.Id;
        });
        if (adding) requested!.Id = savedId;
    }
}
