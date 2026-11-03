using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public sealed record RolePermissionConfigurationData(IReadOnlyList<Role> Roles, IReadOnlyList<Team> Teams,
    IReadOnlyList<PermissionDefinitionDto> Permissions, IReadOnlySet<int> EditablePermissionIds, bool IsAdministrator,
    IReadOnlyList<PermissionProjectDto> Projects, bool CanEditProjectAccess,
    IReadOnlyList<PermissionMemberDto>? Members = null);

// Resolve the actor and current team from the server session, not editable form data.
public sealed class RolePermissionConfigurationService(IPermissionService permissions,
    AuthenticationStateProvider authentication, IAuthorizationService authorization,
    IDbContextFactory<ApplicationDbContext> contextFactory)
{
    private async Task<ClaimsPrincipal> AuthorizeAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (!(await authorization.AuthorizeAsync(user, null, ConfigurationAuthorization.PermissionsAccess)).Succeeded)
            throw new UnauthorizedAccessException("Manage permissions permission is required for the current team.");
        return user;
    }

    public async Task<RolePermissionConfigurationData> GetDataAsync()
    {
        var user = await AuthorizeAsync();
        var roles = await permissions.GetRolesAsync();
        var teams = await permissions.GetTeamsAsync();
        var definitions = await permissions.GetPermissionsAsync();
        // Administrator is a protected system role and is never a selectable target.
        roles = roles.Where(x => !string.Equals(x.Name, AuthorizationRoles.Administrator,
            StringComparison.OrdinalIgnoreCase)).ToArray();
        await using var db = await contextFactory.CreateDbContextAsync();
        var staffId = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedStaffId)
            ? parsedStaffId : 0;
        var isAdministrator = staffId > 0 && await db.Staffs.AsNoTracking()
            .Where(x => x.Id == staffId)
            .Select(x => x.StaffId == "Admin001" || x.TeamMemberships.Any(m => m.IsCurrent && m.Role.Name == AuthorizationRoles.Administrator))
            .SingleOrDefaultAsync();
        if (isAdministrator) return new(roles.Where(x => x.Name == AuthorizationRoles.ProjectManager).ToArray(),
            teams, definitions, definitions.Select(x => x.Id).ToHashSet(), true, [], false);

        var teamId = int.Parse(user.FindFirstValue("team_id")!);
        var ownRoles = await db.TeamMembers.AsNoTracking().Where(x => x.StaffId == staffId && x.IsCurrent && x.TeamId == teamId)
            .Select(x => x.RoleId).ToListAsync();
        if (!await db.TeamMembers.AnyAsync(x => x.StaffId == staffId && x.IsCurrent && x.TeamId == teamId &&
                x.Role.Name == AuthorizationRoles.ProjectManager))
            throw new UnauthorizedAccessException("A current Project Manager membership is required in the session team.");
        var grants = await db.RoleTeamPermissions.AsNoTracking().Where(x => x.StaffId == null && x.TeamId == teamId && x.ProjectId == null)
            .Select(x => new { x.RoleId, x.PermissionId, x.IsDelegated }).ToListAsync();
        // Existing installations may have several role IDs with the system role name.
        // Match the grants by their actual role IDs instead of assuming the name is unique.
        var managerRoleIds = roles.Where(x => x.Name == AuthorizationRoles.ProjectManager).Select(x => x.Id).ToHashSet();
        var ceiling = grants.Where(x => managerRoleIds.Contains(x.RoleId) && !x.IsDelegated)
            .Select(x => x.PermissionId).ToHashSet();
        var actorPermissions = grants.Where(x => ownRoles.Contains(x.RoleId)).Select(x => x.PermissionId).ToHashSet();
        var configurationPermissionIds = definitions
            .Where(IsConfigurationPermission)
            .Select(x => x.Id)
            .ToHashSet();
        var delegateablePermissionIds = actorPermissions.Intersect(ceiling).Except(configurationPermissionIds).ToHashSet();
        var availablePermissions = definitions.Where(x => delegateablePermissionIds.Contains(x.Id)).ToArray();
        var canEditProjects = definitions.Any(x => x.Key == "projects.view" && ceiling.Contains(x.Id)) &&
            await permissions.HasPermissionAsync(staffId, "projects.view", teamId);
        var members = await permissions.GetDelegatableMembersAsync(staffId, teamId);
        return new([], teams.Where(x => x.Id == teamId).ToArray(), availablePermissions,
            delegateablePermissionIds, false, [], canEditProjects, members);
    }

    private async Task<(int ActorId, int TeamId)> EnsureMembersAsync(IReadOnlyCollection<int> memberIds)
    {
        var user = await AuthorizeAsync();
        var data = await GetDataAsync();
        if (data.IsAdministrator || data.Teams.Count != 1 || memberIds.Count == 0 ||
            memberIds.Any(id => data.Members?.Any(m => m.Id == id) != true))
            throw new UnauthorizedAccessException("Select current members of your locked team.");
        return (int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), data.Teams[0].Id);
    }

    public async Task<IReadOnlyList<PermissionProjectDto>> GetMemberProjectsAsync(IReadOnlyCollection<int> memberIds)
    {
        var scope = await EnsureMembersAsync(memberIds);
        return await permissions.GetMemberProjectsAsync(scope.ActorId, scope.TeamId, memberIds);
    }

    public async Task<IReadOnlyList<PermissionSelectionDto>> GetMemberSelectionAsync(IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds)
    {
        var scope = await EnsureMembersAsync(memberIds);
        var data = await GetDataAsync();
        return (await permissions.GetMemberSelectionAsync(scope.ActorId, scope.TeamId, memberIds, projectIds))
            .Where(p => data.EditablePermissionIds.Contains(p.PermissionId)).ToArray();
    }

    public async Task SaveMembersAsync(IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds, IReadOnlyDictionary<int, bool?> selections)
    {
        var scope = await EnsureMembersAsync(memberIds);
        await permissions.SaveMemberPermissionsAsync(scope.ActorId, scope.TeamId, memberIds, projectIds, selections);
    }

    public async Task<IReadOnlyList<PermissionSelectionDto>> GetSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds)
    {
        await EnsureScopeAsync(roleId, teamIds);
        var selection = await permissions.GetSelectionAsync(roleId, teamIds);
        // Keep the read path scoped too: a delegated manager must not learn about
        // assignments outside the permissions they are allowed to delegate.
        var data = await GetDataAsync();
        if (data.IsAdministrator) return selection;
        return selection.Where(x => data.EditablePermissionIds.Contains(x.PermissionId)).ToArray();
    }

    public async Task<IReadOnlyList<int>> GetProjectSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds)
    {
        await EnsureScopeAsync(roleId, teamIds);
        var data = await GetDataAsync();
        if (data.IsAdministrator || !data.CanEditProjectAccess) return [];
        return await permissions.GetProjectSelectionAsync(roleId, teamIds.Single());
    }

    public async Task SaveAsync(int roleId, IReadOnlyCollection<int> teamIds, IReadOnlyDictionary<int, bool?> selections,
        IReadOnlyCollection<int>? projectIds = null)
    {
        var user = await EnsureScopeAsync(roleId, teamIds);
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) || actorId <= 0)
            throw new UnauthorizedAccessException("An authenticated staff account is required.");
        // The existing service additionally validates role/team grants on every write.
        await permissions.SaveConfigurationAsync(actorId, roleId, teamIds, selections, projectIds);
    }

    private async Task<ClaimsPrincipal> EnsureScopeAsync(int roleId, IReadOnlyCollection<int> teamIds)
    {
        var user = await AuthorizeAsync();
        var data = await GetDataAsync();
        if (teamIds.Count == 0 || teamIds.Any(x => !data.Teams.Any(t => t.Id == x)) || !data.Roles.Any(x => x.Id == roleId))
            throw new UnauthorizedAccessException("Delegated permission management is limited to eligible roles in your current team.");
        return user;
    }

    private static bool IsConfigurationPermission(PermissionDefinitionDto permission) =>
        permission.Key.StartsWith("organization.", StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(permission.Module, "Configuration", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(permission.Key, "externalreviews.setup", StringComparison.OrdinalIgnoreCase)) ||
        string.Equals(permission.Key, "holidays.manage", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(permission.Key, "permissions.manage", StringComparison.OrdinalIgnoreCase);
}
