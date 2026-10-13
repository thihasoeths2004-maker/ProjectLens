using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public sealed record RolePermissionConfigurationData(IReadOnlyList<Role> Roles, IReadOnlyList<Team> Teams,
    IReadOnlyList<PermissionDefinitionDto> Permissions, IReadOnlySet<int> EditablePermissionIds, bool IsAdministrator);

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
        if (isAdministrator) return new(roles, teams, definitions, definitions.Select(x => x.Id).ToHashSet(), true);

        var teamId = int.Parse(user.FindFirstValue("team_id")!);
        var ownRoles = await db.TeamMembers.AsNoTracking().Where(x => x.StaffId == staffId && x.IsCurrent && x.TeamId == teamId)
            .Select(x => x.RoleId).ToListAsync();
        var grants = await db.RoleTeamPermissions.AsNoTracking().Where(x => x.TeamId == teamId)
            .Select(x => new { x.RoleId, x.PermissionId }).ToListAsync();
        var actorPermissions = grants.Where(x => ownRoles.Contains(x.RoleId)).Select(x => x.PermissionId).ToHashSet();
        var configurationPermissionIds = definitions
            .Where(IsConfigurationPermission)
            .Select(x => x.Id)
            .ToHashSet();
        var delegateablePermissionIds = actorPermissions.Except(configurationPermissionIds).ToHashSet();
        var protectedRoles = grants.Where(x => configurationPermissionIds.Contains(x.PermissionId) ||
                !delegateablePermissionIds.Contains(x.PermissionId))
            .Select(x => x.RoleId).ToHashSet();
        var editableRoles = roles.Where(x => !ownRoles.Contains(x.Id) && !protectedRoles.Contains(x.Id)).ToArray();
        var availablePermissions = definitions.Where(x => delegateablePermissionIds.Contains(x.Id)).ToArray();
        return new(editableRoles, teams.Where(x => x.Id == teamId).ToArray(), availablePermissions,
            delegateablePermissionIds, false);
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

    public async Task SaveAsync(int roleId, IReadOnlyCollection<int> teamIds, IReadOnlyDictionary<int, bool?> selections)
    {
        var user = await EnsureScopeAsync(roleId, teamIds);
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) || actorId <= 0)
            throw new UnauthorizedAccessException("An authenticated staff account is required.");
        // The existing service additionally validates role/team grants on every write.
        await permissions.SaveAsync(actorId, roleId, teamIds, selections);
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
        string.Equals(permission.Module, "Configuration", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(permission.Key, "holidays.manage", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(permission.Key, "permissions.manage", StringComparison.OrdinalIgnoreCase);
}
