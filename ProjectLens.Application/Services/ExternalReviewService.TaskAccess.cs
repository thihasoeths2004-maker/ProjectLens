using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services;

public sealed partial class ExternalReviewService
{
    private static IQueryable<int> ManagedTeams(ApplicationDbContext db, int actor) =>
        db.TeamMembers.AsNoTracking().Where(m => m.StaffId == actor && m.IsCurrent &&
            m.Role.Name == ExternalReviewRules.ProjectManagerRole).Select(m => m.TeamId);

    private async Task<bool> CanManageAllTasksAsync(ApplicationDbContext db, int actor, int projectId, CancellationToken ct) =>
        await permissions.IsAdministratorAsync(actor, ct) ||
        await ManagedTeams(db, actor).AnyAsync(team => db.Projects.Any(p => p.Id == projectId && p.TeamId == team), ct);

    // Call after project/action authorization. Under the write transaction this read also
    // holds the assignment stable until commit, including when the finding changes tasks.
    private static async Task RequireOwnedTaskAsync(ApplicationDbContext db, int actor, int projectId, int taskId, CancellationToken ct)
    {
        if (!await db.TaskDetails.AsNoTracking().AnyAsync(t => t.Id == taskId && t.ProjectPhase.ProjectId == projectId && t.StaffId == actor, ct))
            throw new UnauthorizedAccessException("You can only change reviews for tasks currently assigned to you. Refresh the register and try again.");
    }

    private static ExternalReviewFindingActions FindingActions(ExternalReviewPermissions grants, bool taskAllowed) =>
        new(grants.Edit && taskAllowed, grants.Delete && taskAllowed);

    // General lookups remain unchanged for reporting and mapping setup. Only editor task
    // choices are filtered, and opening an existing finding rechecks its original task.
    public async Task<ExternalReviewLookups> GetEditorLookupsAsync(int projectId, int? findingId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, projectId, findingId.HasValue ? ExternalReviewRules.Edit : ExternalReviewRules.Add, cancellationToken);
        var unrestricted = await CanManageAllTasksAsync(db, actor, projectId, cancellationToken);
        if (findingId.HasValue)
        {
            var taskId = await db.ExternalReviews.AsNoTracking().Where(r => r.ProjectId == projectId && r.Id == findingId.Value)
                .Select(r => (int?)r.TaskDetailId).SingleOrDefaultAsync(cancellationToken);
            if (!taskId.HasValue) throw Changed();
            if (!unrestricted) await RequireOwnedTaskAsync(db, actor, projectId, taskId.Value, cancellationToken);
        }
        var lookups = await GetLookupsAsync(projectId, cancellationToken);
        return lookups with
        {
            Tasks = unrestricted ? lookups.Tasks : lookups.Tasks.Where(t => t.StaffId == actor).ToArray(),
            TasksRestrictedToAssignee = !unrestricted
        };
    }

    public async Task<ExternalReviewFindingActions> GetFindingActionsAsync(int projectId, int findingId, CancellationToken cancellationToken = default)
    {
        var grants = await GetPermissionsAsync(projectId, cancellationToken);
        if (!grants.View || (!grants.Edit && !grants.Delete)) return ExternalReviewFindingActions.None;
        var actor = await ActorAsync();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var finding = await db.ExternalReviews.AsNoTracking().Where(r => r.ProjectId == projectId && r.Id == findingId)
            .Select(r => new { r.TaskDetail.StaffId }).SingleOrDefaultAsync(cancellationToken);
        if (finding == null) return ExternalReviewFindingActions.None;
        return FindingActions(grants, await CanManageAllTasksAsync(db, actor, projectId, cancellationToken) || finding.StaffId == actor);
    }
}
