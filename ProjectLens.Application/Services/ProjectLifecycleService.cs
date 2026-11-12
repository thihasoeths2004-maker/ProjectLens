using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

// Lifecycle authorization is enforced here; archived-content write restrictions are deferred.
public sealed class ProjectLifecycleService(IDbContextFactory<ApplicationDbContext> factory,
    ICurrentUserService currentUser, IPermissionService permissions) : IProjectLifecycleService
{
    private async Task<bool> AuthorizeAsync(Project project)
    {
        var actor = await currentUser.GetUserIdAsync();
        if (actor is not > 0 || !await currentUser.IsAuthenticatedAsync()) throw new UnauthorizedAccessException("Sign in to manage projects.");
        var manage = await permissions.HasProjectPermissionAsync(actor.Value, "projects.manage", project.Id);
        if (!manage) throw new UnauthorizedAccessException("Manage projects permission is required for this project's team.");
        return manage;
    }

    private static async Task<ProjectLifecycleDto> DescribeAsync(ApplicationDbContext db, Project project,
        bool manage, bool delete)
    {
        var details = db.TaskDetails.Where(x => x.ProjectPhase.ProjectId == project.Id);
        var taskIds = details.Select(x => x.TaskId).Union(db.TaskCustomValues
            .Where(x => x.CustomField.ProjectPhase.ProjectId == project.Id).Select(x => x.TaskId));
        return new(project.Id, project.Name, project.ArchivedAtUtc.HasValue,
            await taskIds.CountAsync(),
            await details.Where(x => x.TaskStatus != WBSDefaults.TASK_STATUS_COMPLETED && x.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED).Select(x => x.TaskId).Distinct().CountAsync(),
            await db.ProjectPhases.CountAsync(x => x.ProjectId == project.Id),
            await db.MemberAssignedProjects.Where(x => x.ProjectId == project.Id && x.IsCurrent && x.EndDate == null).Select(x => x.StaffId).Distinct().CountAsync(),
            await db.ExternalReviews.CountAsync(x => x.ProjectId == project.Id), manage, delete);
    }

    public async Task<ProjectLifecycleDto> GetAsync(int projectId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(x => x.Id == projectId)
            ?? throw new InvalidOperationException("The project no longer exists. Refresh the list.");
        var access = await AuthorizeAsync(project);
        return await DescribeAsync(db, project, access, access);
    }

    public async Task ApplyAsync(int projectId, ProjectLifecycleAction action, string confirmationName)
    {
        if (!Enum.IsDefined(action)) throw new ArgumentException("Invalid project action.");
        await using var strategyDb = await factory.CreateDbContextAsync();
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            // Counts, state checks and removal share a transaction, preventing concurrent task
            // creation from slipping between the eligibility check and project deletion.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == projectId)
                ?? throw new InvalidOperationException("The project no longer exists. Refresh the list.");
            var access = await AuthorizeAsync(project);
            if (!string.Equals(confirmationName, project.Name, StringComparison.Ordinal))
                throw new ArgumentException("Type the project name exactly as shown. If it changed, close and reopen this dialog.");

            switch (action)
            {
                case ProjectLifecycleAction.Archive:
                    if (project.ArchivedAtUtc.HasValue) throw new InvalidOperationException("This project is already archived.");
                    project.ArchivedAtUtc = DateTime.UtcNow;
                    break;
                case ProjectLifecycleAction.Restore:
                    if (!project.ArchivedAtUtc.HasValue) throw new InvalidOperationException("This project is already restored.");
                    project.ArchivedAtUtc = null;
                    break;
                case ProjectLifecycleAction.Delete:
                    var summary = await DescribeAsync(db, project, access, access);
                    if (!summary.IsArchived) throw new InvalidOperationException("Archive the project before permanently deleting it.");
                    if (summary.HasWork) throw new InvalidOperationException("This project contains tasks or review records. Keep it archived to preserve its history.");
                    // Remove project-owned configuration only. Shared phases, staff and history survive.
                    var phases = await db.ProjectPhases.Where(x => x.ProjectId == projectId)
                        .Include(x => x.ProjectPhaseCustomFields).ToListAsync();
                    var phaseIds = phases.Select(x => x.Id).ToArray();
                    var mappings = await db.ExternalReviewPhaseMappings.Where(x => phaseIds.Contains(x.ProjectPhaseId)).ToListAsync();
                    db.ExternalReviewPhaseMappings.RemoveRange(mappings);
                    db.ProjectPhaseCustomFields.RemoveRange(phases.SelectMany(x => x.ProjectPhaseCustomFields));
                    db.ProjectPhases.RemoveRange(phases);
                    db.MemberAssignedProjects.RemoveRange(await db.MemberAssignedProjects.Where(x => x.ProjectId == projectId).ToListAsync());
                    db.SystemSettings.RemoveRange(await db.SystemSettings.Where(x => x.ProjectId == projectId).ToListAsync());
                    db.RoleTeamPermissions.RemoveRange(await db.RoleTeamPermissions.Where(x => x.ProjectId == projectId).ToListAsync());
                    db.Projects.Remove(project);
                    break;
            }
            // The existing audit interceptor records archive/restore fields and deletion.
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }
}
