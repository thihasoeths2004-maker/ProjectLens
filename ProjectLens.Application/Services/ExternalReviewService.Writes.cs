using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Exceptions;

namespace ProjectLens.Application.Services;

public sealed partial class ExternalReviewService
{
    // Resolve task ownership and mother/category consistency again before each save.
    public async Task<ExternalReviewRow> SaveAsync(ExternalReviewSave request, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
            var actor = await AuthorizeAsync(db, request.ProjectId, request.Id.HasValue ? ExternalReviewRules.Edit : ExternalReviewRules.Add, cancellationToken);
            var unrestricted = await CanManageAllTasksAsync(db, actor, request.ProjectId, cancellationToken);
            var existing = request.Id.HasValue ? await db.ExternalReviews.SingleOrDefaultAsync(r => r.Id == request.Id && r.ProjectId == request.ProjectId, cancellationToken) : null;
            if (request.Id.HasValue && existing is null) throw Changed();
            if (existing != null)
            {
                if (!unrestricted) await RequireOwnedTaskAsync(db, actor, request.ProjectId, existing.TaskDetailId, cancellationToken);
                CheckVersion(existing.RowVersion, request.RowVersion);
            }
            var number = Required(request.ReviewNo, 50, "Review No", ExternalReviewField.ReviewNo);
            if (number.IndexOfAny([',', ';', '\r', '\n']) >= 0)
                throw new ExternalReviewValidationException(ExternalReviewField.ReviewNo, "Enter one Review No per review. Use Save & add another for multiple reviews.");
            var point = Optional(request.ReviewPoint, 2000, "Review", ExternalReviewField.ReviewPoint);
            var remark = Optional(request.Remark, 2000, "Remark", ExternalReviewField.Remark);
            var detail = await db.TaskDetails.AsNoTracking().Where(t => t.Id == request.TaskDetailId && t.ProjectPhase.ProjectId == request.ProjectId)
                .Select(t => new { t.ProjectPhaseId, t.StaffId }).SingleOrDefaultAsync(cancellationToken);
            if (detail is null) throw new ExternalReviewValidationException(ExternalReviewField.TaskDetailId, "Choose a task belonging to the selected project phase.");
            // Resolve the current task assignee again so disabled form values cannot override it.
            if (detail.StaffId is not { } memberId)
                throw new ExternalReviewValidationException(ExternalReviewField.MemberId, "Assign a responsible member to the selected task first.");
            if (!unrestricted && memberId != actor)
                throw new ExternalReviewValidationException(ExternalReviewField.TaskDetailId, "Choose a task currently assigned to you. Its assignment may have changed; refresh and reopen the review.");
            if (request.MemberId != memberId)
                throw new ExternalReviewValidationException(ExternalReviewField.MemberId, "The responsible member must match the task's current assignee. Refresh and reopen the review.");
            var mapping = await db.ExternalReviewPhaseMappings.AsNoTracking().Where(m => m.ProjectPhaseId == detail.ProjectPhaseId)
                .Select(m => new { m.ReviewPhaseId, m.ReviewPhase.IsActive }).SingleOrDefaultAsync(cancellationToken);
            if (mapping is null) throw new ExternalReviewValidationException(ExternalReviewField.ProjectPhaseId, "Configure a standard review phase for this project phase first.");
            if (!mapping.IsActive && (existing is null || existing.ReviewPhaseId != mapping.ReviewPhaseId || existing.TaskDetailId != request.TaskDetailId))
                throw new ExternalReviewValidationException(ExternalReviewField.ReviewPhaseId, "Choose an active standard review phase.");
            var category = await db.ExternalReviewPhaseCategories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CategoryId && c.ReviewPhaseId == mapping.ReviewPhaseId, cancellationToken);
            if (category is null || (!category.IsActive && existing?.ReviewPhaseCategoryId != category.Id))
                throw new ExternalReviewValidationException(ExternalReviewField.CategoryId, "Choose an active category belonging to the task's standard review phase.");
            if (existing is null || existing.MemberId != memberId || existing.ReviewDate != request.ReviewDate)
                if (!await db.MemberAssignedProjects.AnyAsync(m => m.ProjectId == request.ProjectId && m.StaffId == memberId &&
                        m.StartDate <= request.ReviewDate && (!m.EndDate.HasValue || m.EndDate >= request.ReviewDate), cancellationToken))
                    throw new ExternalReviewValidationException(ExternalReviewField.MemberId, "Choose a responsible member assigned to this project on the review date.");
            if (await db.ExternalReviews.AnyAsync(r => r.ProjectId == request.ProjectId && r.ReviewNo == number && (!request.Id.HasValue || r.Id != request.Id), cancellationToken))
                throw new DuplicateExternalReviewNumberException();
            var entity = existing ?? new ExternalReview { ProjectId = request.ProjectId, CreatedById = actor };
            entity.TaskDetailId = request.TaskDetailId; entity.ProjectPhaseId = detail.ProjectPhaseId; entity.ReviewPhaseId = mapping.ReviewPhaseId;
            entity.ReviewPhaseCategoryId = category.Id; entity.MemberId = memberId; entity.ReviewNo = number;
            entity.ReviewDate = request.ReviewDate; entity.ReviewPoint = point; entity.Remark = remark;
            if (existing is null) db.ExternalReviews.Add(entity);
            try { await db.SaveChangesAsync(cancellationToken); await transaction.CommitAsync(cancellationToken); }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            { throw new DuplicateExternalReviewNumberException(ex); }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
            { throw new InvalidOperationException("The task, phase, category or member changed. Refresh and try again.", ex); }
            return await db.ExternalReviews.AsNoTracking().Where(r => r.Id == entity.Id).Select(RowProjection).SingleAsync(cancellationToken);
        });
    }

    // RowVersion protects deletion just as it protects edits.
    public async Task DeleteAsync(int projectId, int id, byte[] rowVersion, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
            var actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Delete, cancellationToken);
            var entity = await db.ExternalReviews.SingleOrDefaultAsync(r => r.Id == id && r.ProjectId == projectId, cancellationToken);
            if (entity is null) throw Changed();
            if (!await CanManageAllTasksAsync(db, actor, projectId, cancellationToken))
                await RequireOwnedTaskAsync(db, actor, projectId, entity.TaskDetailId, cancellationToken);
            CheckVersion(entity.RowVersion, rowVersion);
            db.Remove(entity);
            try { await db.SaveChangesAsync(cancellationToken); await transaction.CommitAsync(cancellationToken); }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
        });
    }

    private static string Required(string? value, int maxLength, string label, ExternalReviewField? field = null)
    {
        var text = value?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
        {
            var message = $"{label} is required and must contain at most {maxLength} characters.";
            throw field.HasValue ? new ExternalReviewValidationException(field.Value, message) : new InvalidOperationException(message);
        }
        return text;
    }
    private static string? Optional(string? value, int maxLength, string label, ExternalReviewField? field = null)
    {
        var text = value?.Trim();
        if (text?.Length > maxLength)
        {
            var message = $"{label} must contain at most {maxLength} characters.";
            throw field.HasValue ? new ExternalReviewValidationException(field.Value, message) : new InvalidOperationException(message);
        }
        return string.IsNullOrEmpty(text) ? null : text;
    }
    private static void CheckVersion(byte[] current, byte[] supplied)
    {
        if (supplied is null || supplied.Length != 8 || !current.SequenceEqual(supplied)) throw Changed();
    }
    private static InvalidOperationException Changed(Exception? inner = null) =>
        new("This record changed or was removed. Refresh and reopen it before trying again.", inner);
}
