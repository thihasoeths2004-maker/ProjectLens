using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Models;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

// Resolve the actor from the authenticated server context and read grants on every operation.
public sealed class StaffManagementAuthorization(
    ICurrentUserService currentUser,
    IPermissionService permissions,
    IStaffDirectoryRepository repository) : IStaffManagementAuthorization
{
    public async Task<bool> CanManageAsync(int? staffId = null, int? teamId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureCanManageAsync(staffId, teamId, cancellationToken: cancellationToken);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    public async Task EnsureCanManageAsync(int? staffId = null, int? teamId = null, int? roleId = null,
        string? employeeId = null, CancellationToken cancellationToken = default)
    {
        var actorId = await currentUser.GetUserIdAsync();
        if (!await currentUser.IsAuthenticatedAsync() || actorId is null or <= 0)
            throw Denied();
        var actor = await repository.GetManagementScopeAsync(actorId.Value, cancellationToken);
        if (actor is null || (actor.Status == StaffMembershipStatus.Inactive && !actor.IsAdministrator)) throw Denied();
        if (actor.IsAdministrator) return;

        var currentTeamId = await currentUser.GetTeamIdAsync();
        if (currentTeamId is null or <= 0 ||
            !await permissions.HasPermissionAsync(actorId.Value, "staff.manage", currentTeamId, cancellationToken))
            throw Denied();

        var affectedTeams = new HashSet<int>();
        StaffManagementScope? target = null;
        if (staffId.HasValue)
        {
            target = await repository.GetManagementScopeAsync(staffId.Value, cancellationToken);
            // Staff changes require permission across the current or most recently ended teams.
            if (target is null || target.IsAdministrator || target.TeamIds.Count == 0) throw Denied();
            affectedTeams.UnionWith(target.TeamIds);
        }
        if (teamId.HasValue) affectedTeams.Add(teamId.Value);
        foreach (var affectedTeam in affectedTeams.Where(id => id != currentTeamId.Value))
            if (affectedTeam <= 0 || !await permissions.HasPermissionAsync(
                actorId.Value, "staff.manage", affectedTeam, cancellationToken)) throw Denied();

        // Admin001 is also recognized as Administrator at login, regardless of the assigned role.
        if (string.Equals(employeeId?.Trim(), "Admin001", StringComparison.OrdinalIgnoreCase)) throw Denied();
        if (roleId.HasValue)
        {
            var role = (await repository.GetRolesAsync(cancellationToken)).SingleOrDefault(x => x.Id == roleId);
            if (role is null || string.Equals(role.Name, "Administrator", StringComparison.OrdinalIgnoreCase)) throw Denied();
            if (target is null || target.PrimaryRoleId != roleId || target.PrimaryTeamId != teamId)
            {
                if (string.Equals(role.Name, ProjectLens.Domain.Entities.PermissionScope.ProjectManagerRole, StringComparison.OrdinalIgnoreCase)) throw Denied();
                if (teamId is null or <= 0) throw Denied();
                // A manager may assign only permissions they already hold in the destination team.
                var selection = await permissions.GetSelectionAsync(roleId.Value, [teamId.Value], cancellationToken);
                var definitions = await permissions.GetPermissionsAsync(cancellationToken);
                foreach (var definition in definitions.Where(d => selection.Any(s => s.PermissionId == d.Id && s.IsSelected == true)))
                    if (!await permissions.HasPermissionAsync(actorId.Value, definition.Key, teamId, cancellationToken)) throw Denied();
                foreach (var projectId in await permissions.GetProjectSelectionAsync(roleId.Value, teamId.Value, cancellationToken))
                    if (!await permissions.HasProjectPermissionAsync(actorId.Value, "projects.view", projectId, cancellationToken)) throw Denied();
            }
        }
    }

    private static UnauthorizedAccessException Denied() =>
        new("Manage Staff permission is required for all affected teams. Only an Administrator can manage administrator accounts or grant higher privileges.");
}
