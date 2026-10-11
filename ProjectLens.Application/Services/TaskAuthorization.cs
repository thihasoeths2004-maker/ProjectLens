using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class TaskAuthorization(ICurrentUserService currentUser, IPermissionService permissions,
    IDbContextFactory<ApplicationDbContext> contextFactory) : ITaskAuthorization
{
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
        return new(
            await permissions.HasPermissionAsync(staffId, "tasks.view", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.create", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.edit", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.delete", teamId),
            await permissions.HasPermissionAsync(staffId, "tasks.export", teamId));
    }

    public async Task EnsurePermissionAsync(int projectId, string permissionKey)
    {
        if (permissionKey is not ("tasks.view" or "tasks.create" or "tasks.edit" or "tasks.delete" or "tasks.export"))
            throw new ArgumentException("Unknown task permission.", nameof(permissionKey));
        var context = await GetContextAsync(projectId);
        if (context is null || !await permissions.HasPermissionAsync(context.Value.StaffId, permissionKey, context.Value.TeamId))
            throw new UnauthorizedAccessException("You do not have permission to perform this task action for the project's team.");
    }
}
