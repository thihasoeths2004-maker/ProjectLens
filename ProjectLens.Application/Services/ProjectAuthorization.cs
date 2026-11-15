using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class ProjectAuthorization(ICurrentUserService currentUser, IPermissionService permissions) : IProjectAuthorization
{
    private async Task<int> ActorAsync()
    {
        var actorId = await currentUser.GetUserIdAsync();
        if (!await currentUser.IsAuthenticatedAsync() || actorId is null or <= 0) throw Denied();
        return actorId.Value;
    }

    public async Task<bool> CanAsync(int projectId, string permissionKey) => projectId > 0 &&
        await permissions.HasProjectPermissionAsync(await ActorAsync(), permissionKey, projectId);

    public async Task EnsureAsync(int projectId, string permissionKey)
    {
        if (!await CanAsync(projectId, permissionKey)) throw Denied();
    }

    // Task creation and task phase readers need project metadata without requiring projects.view.
    public async Task EnsureReadAsync(int projectId)
    {
        if (!await CanAsync(projectId, "projects.view") && !await CanAsync(projectId, "tasks.view")) throw Denied();
    }

    public async Task<int> EnsureTeamManagementAsync(int teamId, int? expectedStaffId = null, bool requireTeamGrant = false,
        string permissionKey = "projects.edit")
    {
        var actorId = await ActorAsync();
        if (expectedStaffId.HasValue && actorId != expectedStaffId.Value) throw Denied();
        if (teamId <= 0) throw Denied();
        if (await permissions.IsAdministratorAsync(actorId)) return actorId;
        if (await currentUser.GetTeamIdAsync() != teamId) throw Denied();
        if (requireTeamGrant)
        {
            if (!await permissions.HasTeamPermissionAsync(actorId, permissionKey, teamId)) throw Denied();
        }
        else if (!await permissions.HasPermissionAsync(actorId, "projects.view", teamId) ||
            !await permissions.HasPermissionAsync(actorId, permissionKey, teamId)) throw Denied();
        return actorId;
    }

    public async Task<IReadOnlyList<int>> GetAccessibleIdsAsync(string permissionKey, int? teamId = null) =>
        await permissions.GetAccessibleProjectIdsAsync(await ActorAsync(), permissionKey, teamId);

    private static UnauthorizedAccessException Denied() => new("You do not have access or the required permission for this project.");
}
