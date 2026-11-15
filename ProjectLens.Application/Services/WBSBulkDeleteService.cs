using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class WBSBulkDeleteService(IDbContextFactory<ApplicationDbContext> factory,
    ICurrentUserService currentUser, PermissionService permissions, ILogger<WBSBulkDeleteService> logger)
    : IWBSBulkDeleteService
{
    private const int BatchSize = 200;

    public async Task<bool> CanDeleteAsync(int projectId)
    {
        if (projectId <= 0) return false;
        await using var db = await factory.CreateDbContextAsync();
        try
        {
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId);
            await AuthorizeAsync(db, project, CancellationToken.None);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    public async Task<WBSBulkDeletePreview> PreviewAsync(int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        await AuthorizeAsync(db, project, cancellationToken);
        return (await CaptureAsync(db, project!, cancellationToken)).Preview;
    }

    public async Task DeleteAsync(WBSBulkDeletePreview preview, string confirmationName,
        Func<WBSBulkDeleteProgress, Task> reportProgress, Func<Task<bool>> tryBeginCommit, CancellationToken cancellationToken)
    {
        var projectId = preview.ProjectId;
        var correlationId = Guid.NewGuid().ToString("N");
        var commitStarted = false;
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            if (commitStarted)
                throw new InvalidOperationException("The deletion outcome could not be confirmed. Refresh WBS before taking another action.");
            await reportProgress(new(WBSBulkDeleteStep.Checking, 0));
            await using var db = await factory.CreateDbContextAsync(token);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            try
            {
                // WBS writers hold an update lock on the project and review writers hold a
                // shared lock through commit. Drain both before reading the deletion scope.
                var project = await db.Projects
                    .FromSqlInterpolated($"SELECT * FROM [Projects] WITH (XLOCK, HOLDLOCK) WHERE [Id] = {projectId}")
                    .AsNoTracking().SingleOrDefaultAsync(token);
                var actor = await AuthorizeAsync(db, project, token);
                var snapshot = await CaptureAsync(db, project!, token);
                if (snapshot.Preview != preview || !string.Equals(confirmationName, project!.Name, StringComparison.Ordinal))
                    throw new InvalidOperationException("The project or its WBS records changed. Reopen the dialog to review the current totals.");
                if (preview.Tasks == 0)
                    throw new InvalidOperationException("This project has no WBS tasks to delete.");

                await RemoveRecordsAsync(db, snapshot, reportProgress, token);
                db.AuditLogs.Add(new AuditLog
                {
                    EntityName = "WBS", EntityId = projectId, ProjectId = projectId, Action = "Delete",
                    ChangedByStaffId = actor, ChangedAt = DateTime.UtcNow, Source = "Application",
                    Reason = "Deleted all WBS tasks and linked reviews", CorrelationId = correlationId,
                    ChangesJson = JsonSerializer.Serialize(new Dictionary<string, object>
                    {
                        ["WBS tasks"] = new { old = preview.Tasks, @new = 0 },
                        ["Task phase details"] = new { old = preview.PhaseDetails, @new = 0 },
                        ["Task custom values"] = new { old = preview.CustomValues, @new = 0 },
                        ["External reviews"] = new { old = preview.Reviews, @new = 0 }
                    })
                });
                await db.SaveChangesAsync(token);
                token.ThrowIfCancellationRequested();
                // The dialog serializes this decision with its Cancel handler.
                if (!await tryBeginCommit())
                    throw new OperationCanceledException(token);
                commitStarted = true;
            }
            catch
            {
                try { await transaction.RollbackAsync(CancellationToken.None); }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "SQL could not roll back the WBS deletion transaction for project {ProjectId}", projectId);
                }
                token.ThrowIfCancellationRequested();
                throw;
            }

            try
            {
                await transaction.CommitAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Never replay the deletion after the commit decision. The audit row
                // is a durable receipt if SQL committed but the client lost the response.
                logger.LogWarning(ex, "WBS bulk delete commit response failed for project {ProjectId}", projectId);
                await transaction.DisposeAsync();
                if (!await HasCommitReceiptAsync(projectId, correlationId))
                    throw new InvalidOperationException("The deletion outcome could not be confirmed. Close this dialog and refresh WBS before taking another action.", ex);
            }
        }, cancellationToken);
    }

    private async Task<int> AuthorizeAsync(ApplicationDbContext db, Project? project, CancellationToken ct)
    {
        var actor = await currentUser.GetUserIdAsync();
        // Bulk deletion is a separate operation with access across project lifecycles.
        if (project == null || actor is null or <= 0 || !await currentUser.IsAuthenticatedAsync() ||
            !await TaskAuthorization.CanManageProjectTasksAsync(db, actor.Value, project.TeamId, ct) ||
            !await permissions.HasProjectPermissionAsync(db, actor.Value, "tasks.view", project.Id, ct) ||
            !await permissions.HasProjectPermissionAsync(db, actor.Value, "tasks.delete", project.Id, ct) ||
            !await permissions.HasProjectPermissionAsync(db, actor.Value, ExternalReviewRules.View, project.Id, ct) ||
            !await permissions.HasProjectPermissionAsync(db, actor.Value, ExternalReviewRules.Delete, project.Id, ct))
            throw new UnauthorizedAccessException("Only Administrators and this project's Project Managers with task and external review deletion permissions can delete all WBS tasks.");
        return actor.Value;
    }

    private async Task<bool> HasCommitReceiptAsync(int projectId, string correlationId)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            return await db.AuditLogs.AnyAsync(log => log.ProjectId == projectId && log.CorrelationId == correlationId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not verify the WBS deletion receipt for project {ProjectId}", projectId);
            return false;
        }
    }

    private static async Task<Snapshot> CaptureAsync(ApplicationDbContext db, Project project, CancellationToken ct)
    {
        var details = await db.TaskDetails.AsNoTracking().Where(d => d.ProjectPhase.ProjectId == project.Id)
            .OrderBy(d => d.Id)
            .Select(d => new
            {
                d.Id, d.ProjectPhaseId, d.TaskId, d.Task.Name, d.StaffId, d.InternalReviewerId, d.TaskStatus,
                d.PlanStartDate, d.PlanEndDate, d.ActualStartDate, d.ActualEndDate, d.ManHours, d.ActualManHours, d.Remark
            }).ToListAsync(ct);
        var custom = await db.TaskCustomValues.AsNoTracking().Where(v => v.CustomField.ProjectPhase.ProjectId == project.Id)
            .OrderBy(v => v.Id).Select(v => new { v.Id, v.TaskId, v.CustomFieldId, v.Value }).ToListAsync(ct);
        var reviews = await db.ExternalReviews.AsNoTracking().Where(r => r.ProjectId == project.Id)
            .OrderBy(r => r.Id).Select(r => new { r.Id, r.RowVersion }).ToListAsync(ct);
        ct.ThrowIfCancellationRequested();
        // Require a fresh confirmation after changes to the project view or its data.
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { project.Status, project.IsActive, project.ArchivedAtUtc, details, custom, reviews })));
        var taskIds = details.Select(d => d.TaskId).Union(custom.Select(v => v.TaskId)).Order().ToArray();
        return new(new(project.Id, project.Name, taskIds.Length, details.Count, custom.Count, reviews.Count, fingerprint),
            taskIds, details.Select(d => d.Id).ToArray(), custom.Select(v => v.Id).ToArray(), reviews.Select(r => r.Id).ToArray());
    }

    private static async Task RemoveRecordsAsync(ApplicationDbContext db, Snapshot snapshot,
        Func<WBSBulkDeleteProgress, Task> reportProgress, CancellationToken ct)
    {
        var total = (long)snapshot.TaskIds.Length + snapshot.DetailIds.Length + snapshot.ValueIds.Length + snapshot.ReviewIds.Length;
        long processed = 0;

        async Task RunBatches(WBSBulkDeleteStep step, int[] ids, Func<int[], Task> removeBatch)
        {
            ct.ThrowIfCancellationRequested();
            await Report(step);
            foreach (var batch in ids.Chunk(BatchSize))
            {
                ct.ThrowIfCancellationRequested();
                await removeBatch(batch);
                processed += batch.Length;
                await Report(step);
            }
        }

        Task Report(WBSBulkDeleteStep step) => reportProgress(new(step, (int)(99 * processed / total)));

        await RunBatches(WBSBulkDeleteStep.Reviews, snapshot.ReviewIds, async ids =>
        {
            var reviews = await db.ExternalReviews.Where(r => ids.Contains(r.Id)).ToListAsync(ct);
            db.ExternalReviews.RemoveRange(reviews);
            // Keep the same audited deletion behavior as the review register.
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        });
        await RunBatches(WBSBulkDeleteStep.CustomValues, snapshot.ValueIds,
            ids => db.TaskCustomValues.Where(v => ids.Contains(v.Id)).ExecuteDeleteAsync(ct));
        await RunBatches(WBSBulkDeleteStep.PhaseDetails, snapshot.DetailIds,
            ids => db.TaskDetails.Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync(ct));
        await RunBatches(WBSBulkDeleteStep.Tasks, snapshot.TaskIds,
            ids => db.Tasks.Where(t => ids.Contains(t.Id) && !t.TaskDetails.Any() && !t.CustomValues.Any()).ExecuteDeleteAsync(ct));
        ct.ThrowIfCancellationRequested();
        await reportProgress(new(WBSBulkDeleteStep.RecordingAudit, 99));
    }

    private sealed record Snapshot(WBSBulkDeletePreview Preview, int[] TaskIds, int[] DetailIds, int[] ValueIds, int[] ReviewIds);
}
