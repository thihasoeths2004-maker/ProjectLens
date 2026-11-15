using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class TaskAuthorization(ICurrentUserService currentUser, PermissionService permissions,
    IDbContextFactory<ApplicationDbContext> contextFactory) : ITaskAuthorization
{
    public async Task<int?> GetProjectSelectionTeamAsync()
    {
        if (!await currentUser.IsAuthenticatedAsync()) throw Denied();
        var staffId = await currentUser.GetUserIdAsync();
        if (staffId is null or <= 0) throw Denied();
        // Administrator scope comes from current persisted roles, never a team
        // claim or a caller-supplied null/zero team ID.
        if (await permissions.IsAdministratorAsync(staffId.Value)) return null;
        var teamId = await currentUser.GetTeamIdAsync();
        if (teamId is null or <= 0) throw Denied();
        await EnsureStaffPermissionAsync(staffId.Value, teamId.Value, "tasks.view");
        return teamId.Value;
    }

    private async Task<(int StaffId, int TeamId)?> GetContextAsync(int projectId)
    {
        if (projectId <= 0 || !await currentUser.IsAuthenticatedAsync()) return null;
        var staffId = await currentUser.GetUserIdAsync();
        if (staffId is null or <= 0) return null;
        await using var db = await contextFactory.CreateDbContextAsync();
        var teamId = await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => (int?)p.TeamId).SingleOrDefaultAsync();
        return teamId is > 0 ? (staffId.Value, teamId.Value) : null;
    }

    public async Task<TaskPermissionSet> GetPermissionsAsync(int projectId)
    {
        var context = await GetContextAsync(projectId);
        if (context is null) return TaskPermissionSet.None;
        var (staffId, teamId) = context.Value;
        if (!await permissions.HasProjectPermissionAsync(staffId, "tasks.view", projectId)) return TaskPermissionSet.None;
        await using var lifecycleDb = await contextFactory.CreateDbContextAsync();
        var project = await lifecycleDb.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId);
        if (project == null) return TaskPermissionSet.None;
        var editable = TaskProjectLifecycleRules.CanMutate(project.Status, project.IsActive, project.ArchivedAtUtc.HasValue);
        var preparation = TaskProjectLifecycleRules.IsPreparation(project.Status, project.IsActive);
        var reason = editable ? null : project.ArchivedAtUtc.HasValue ? "Archived project — read-only history." :
            project.Status == ProjectLens.Domain.Enums.ProjectStatus.OnHold ? "On hold — resume the project before editing tasks." :
            $"{project.Status} project — read-only history.";
        return new(true,
            editable && await permissions.HasProjectPermissionAsync(staffId, "tasks.create", projectId),
            editable && await permissions.HasProjectPermissionAsync(staffId, "tasks.edit", projectId),
            editable && await permissions.HasProjectPermissionAsync(staffId, "tasks.delete", projectId),
            await permissions.HasProjectPermissionAsync(staffId, "tasks.export", projectId),
            await permissions.HasProjectPermissionAsync(staffId, "tasks.progress.view", projectId), preparation, reason);
    }

    public async Task<TaskPermissionSet> GetTeamPermissionsAsync(int teamId)
    {
        if (teamId <= 0 || !await currentUser.IsAuthenticatedAsync()) return TaskPermissionSet.None;
        var staffId = await currentUser.GetUserIdAsync();
        return staffId is > 0 ? await ReadPermissionsAsync(staffId.Value, teamId) : TaskPermissionSet.None;
    }

    private async Task<TaskPermissionSet> ReadPermissionsAsync(int staffId, int teamId)
    {
        if (!await permissions.HasPermissionAsync(staffId, "tasks.view", teamId)) return TaskPermissionSet.None;
        return new(
            true,
            await permissions.HasPermissionAsync(staffId, "tasks.create", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.edit", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.delete", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.export", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.progress.view", teamId));
    }

    public async Task EnsurePermissionAsync(int projectId, string permissionKey)
    {
        ValidatePermissionKey(permissionKey);
        var context = await GetContextAsync(projectId);
        if (context is null) throw Denied();
        if (!await permissions.HasProjectPermissionAsync(context.Value.StaffId, permissionKey, projectId)) throw Denied();
        if (permissionKey is "tasks.create" or "tasks.edit" or "tasks.delete")
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId);
            if (project == null || !TaskProjectLifecycleRules.CanMutate(project.Status, project.IsActive, project.ArchivedAtUtc.HasValue))
                throw new UnauthorizedAccessException("This project's task history is read-only. Refresh to see its current lifecycle.");
        }
    }

    public async Task<TaskMutationScope> GetMutationScopeAsync(int projectId)
    {
        var actor = await GetContextAsync(projectId) ?? throw Denied();
        var grants = await GetPermissionsAsync(projectId);
        if (!grants.View) throw Denied();
        var manageAll = await permissions.IsAdministratorAsync(actor.StaffId);
        if (!manageAll)
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            // PM is an ownership exception in this project's current team only.
            // It does not confer task grants or administrator scope.
            manageAll = await db.TeamMembers.AsNoTracking().AnyAsync(m => m.StaffId == actor.StaffId &&
                m.IsCurrent && m.TeamId == actor.TeamId && m.Role.Name == "Project Manager");
        }
        return new(actor.StaffId, manageAll, grants.Create, grants.Edit, grants.Delete);
    }

    // Serializable callers hold the grant and role reads until the mutation commits.
    public async Task<TaskMutationScope> GetMutationScopeAsync(ApplicationDbContext db, int projectId)
    {
        var staffId = await currentUser.GetUserIdAsync();
        if (staffId is null or <= 0 || !await currentUser.IsAuthenticatedAsync()) throw Denied();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId);
        if (project == null || !TaskProjectLifecycleRules.CanMutate(project.Status, project.IsActive, project.ArchivedAtUtc.HasValue) ||
            !await permissions.HasProjectPermissionAsync(db, staffId.Value, "tasks.view", projectId))
            throw Denied();
        var manageAll = await CanManageProjectTasksAsync(db, staffId.Value, project.TeamId);
        return new(staffId.Value, manageAll,
            await permissions.HasProjectPermissionAsync(db, staffId.Value, "tasks.create", projectId),
            await permissions.HasProjectPermissionAsync(db, staffId.Value, "tasks.edit", projectId),
            await permissions.HasProjectPermissionAsync(db, staffId.Value, "tasks.delete", projectId));
    }

    internal static async Task<bool> CanManageProjectTasksAsync(ApplicationDbContext db, int staffId, int teamId,
        CancellationToken cancellationToken = default) =>
        await PermissionService.GetAdministratorStatusAsync(db, staffId, cancellationToken) == true ||
        await db.TeamMembers.AsNoTracking().AnyAsync(m => m.StaffId == staffId &&
            m.IsCurrent && m.TeamId == teamId && m.Role.Name == "Project Manager", cancellationToken);

    public async Task<ProjectLens.Shared.DTOs.WBSRowAccessDTO> GetRowAccessAsync(int projectId, int taskId)
    {
        var scope = await GetMutationScopeAsync(projectId);
        await using var db = await contextFactory.CreateDbContextAsync();
        var phases = await db.TaskDetails.AsNoTracking().Where(d => d.TaskId == taskId && d.ProjectPhase.ProjectId == projectId)
            .Select(d => new { d.ProjectPhaseId, d.StaffId }).ToListAsync();
        var hasUnassignedValues = !scope.ManageAllTasks && await db.TaskCustomValues.AsNoTracking().AnyAsync(v => v.TaskId == taskId &&
            v.CustomField.ProjectPhase.ProjectId == projectId && !db.TaskDetails.Any(d => d.TaskId == taskId && d.ProjectPhaseId == v.CustomField.ProjectPhaseId));
        var access = scope.ForRow(phases.Select(p => (p.ProjectPhaseId, p.StaffId)), hasUnassignedValues);
        return access with { CanRenameTask = scope.Edit && phases.Count > 0 &&
            phases.All(p => scope.Owns(p.StaffId)) && !hasUnassignedValues };
    }
    public async Task EnsureTeamPermissionAsync(int teamId, string permissionKey)
    {
        ValidatePermissionKey(permissionKey);
        var staffId = await currentUser.GetUserIdAsync();
        if (teamId <= 0 || staffId is null or <= 0 || !await currentUser.IsAuthenticatedAsync()) throw Denied();
        await EnsureStaffPermissionAsync(staffId.Value, teamId, permissionKey);
    }

    private async Task EnsureStaffPermissionAsync(int staffId, int teamId, string permissionKey)
    {
        if (!await permissions.HasPermissionAsync(staffId, "tasks.view", teamId) ||
            (permissionKey != "tasks.view" && !await permissions.HasPermissionAsync(staffId, permissionKey, teamId)))
            throw Denied();
    }

    private static void ValidatePermissionKey(string permissionKey)
    {
        if (permissionKey is not ("tasks.view" or "tasks.create" or "tasks.edit" or "tasks.delete" or "tasks.export" or "tasks.progress.view"))
            throw new ArgumentException("Unknown task permission.", nameof(permissionKey));
    }

    private static UnauthorizedAccessException Denied() =>
        new("You do not have permission to perform this task action for the project's team.");
}
