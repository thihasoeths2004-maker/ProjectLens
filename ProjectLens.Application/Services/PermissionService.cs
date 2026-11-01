using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Services;

public sealed class PermissionService(IDbContextFactory<ApplicationDbContext> contextFactory) : IPermissionService
{
    public async Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Roles.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Team>> GetTeamsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Teams.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PermissionDefinitionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Permissions.AsNoTracking()
            .OrderBy(x => x.Module).ThenBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new PermissionDefinitionDto(x.Id, x.Key, x.Name, x.Module, x.Description, x.SortOrder))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PermissionSelectionDto>> GetSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var permissions = await db.Permissions.AsNoTracking().OrderBy(x => x.Module).ThenBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(cancellationToken);
        if (teamIds.Count == 0) return permissions.Select(x => new PermissionSelectionDto(x.Id, false)).ToList();
        var teamSet = teamIds.Distinct().ToHashSet();
        var selected = await db.RoleTeamPermissions.AsNoTracking()
            .Where(x => x.RoleId == roleId && teamSet.Contains(x.TeamId))
            .GroupBy(x => x.PermissionId)
            .Select(x => new { x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        return permissions.Select(x => new PermissionSelectionDto(x.Id,
            selected.TryGetValue(x.Id, out var count) ? count == teamSet.Count ? true : count == 0 ? false : null : false)).ToList();
    }

    public async Task SaveAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds, IReadOnlyDictionary<int, bool?> selections, CancellationToken cancellationToken = default)
    {
        var teamSet = teamIds.Distinct().ToHashSet();
        if (teamSet.Count == 0) throw new ArgumentException("Select at least one team.", nameof(teamIds));
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var isAdministrator = await GetAdministratorStatusAsync(db, actorStaffId, cancellationToken);
        if (isAdministrator is null) throw new UnauthorizedAccessException("Permission management access is required.");
        var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == roleId, cancellationToken);
        if (role is null) throw new ArgumentException("The selected role is invalid.", nameof(roleId));
        if (await db.Teams.CountAsync(x => teamSet.Contains(x.Id), cancellationToken) != teamSet.Count) throw new ArgumentException("One or more selected teams are invalid.", nameof(teamIds));
        var permissionIds = selections.Keys.ToHashSet();
        if (await db.Permissions.CountAsync(x => permissionIds.Contains(x.Id), cancellationToken) != permissionIds.Count) throw new ArgumentException("One or more selected permissions are invalid.", nameof(selections));

        var existing = await db.RoleTeamPermissions.Where(x => x.RoleId == roleId && teamSet.Contains(x.TeamId)).ToListAsync(cancellationToken);
        if (isAdministrator == false)
        {
            // Delegation is bounded by actual current memberships and grants, never a role claim alone.
            var memberships = await db.TeamMembers.AsNoTracking()
                .Where(x => x.StaffId == actorStaffId && x.IsCurrent && teamSet.Contains(x.TeamId))
                .Select(x => new { x.TeamId, x.RoleId }).ToListAsync(cancellationToken);
            var actorGrants = await db.RoleTeamPermissions.AsNoTracking()
                .Where(x => teamSet.Contains(x.TeamId) && db.TeamMembers.Any(m => m.StaffId == actorStaffId &&
                    m.IsCurrent && m.TeamId == x.TeamId && m.RoleId == x.RoleId))
                .Select(x => new { x.TeamId, x.PermissionId, x.Permission.Key }).ToListAsync(cancellationToken);
            var configurationPermissionIds = await db.Permissions.AsNoTracking()
                .Where(x => x.Module == "Configuration" || x.Key == "holidays.manage" || x.Key == "permissions.manage")
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);
            var managementId = await db.Permissions.Where(x => x.Key == "permissions.manage")
                .Select(x => x.Id).SingleAsync(cancellationToken);
            if (string.Equals(role.Name, "Administrator", StringComparison.OrdinalIgnoreCase) ||
                memberships.Any(x => x.RoleId == roleId) ||
                teamSet.Any(team => !actorGrants.Any(x => x.TeamId == team && x.Key == "permissions.manage")) ||
                selections.Keys.Any(configurationPermissionIds.Contains) ||
                existing.Any(x => configurationPermissionIds.Contains(x.PermissionId)) ||
                existing.Any(x => x.PermissionId == managementId ||
                    !actorGrants.Any(g => g.TeamId == x.TeamId && g.PermissionId == x.PermissionId)) ||
                selections.Any(x => x.Value == true && (x.Key == managementId ||
                    teamSet.Any(team => !actorGrants.Any(g => g.TeamId == team && g.PermissionId == x.Key)))))
                throw new UnauthorizedAccessException("Delegated permission changes cannot affect your own role, administrator or permission-manager roles, or permissions beyond your grants in each selected team.");
        }
        var now = DateTime.UtcNow;
        foreach (var selection in selections)
        {
            var current = existing.Where(x => x.PermissionId == selection.Key).ToList();
            if (selection.Value is null) continue;
            if (selection.Value.Value)
            {
                foreach (var teamId in teamSet.Except(current.Select(x => x.TeamId)))
                    db.RoleTeamPermissions.Add(new RoleTeamPermission { RoleId = roleId, TeamId = teamId, PermissionId = selection.Key, AssignedAtUtc = now, AssignedByStaffId = actorStaffId });
            }
            else db.RoleTeamPermissions.RemoveRange(current);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> IsAdministratorAsync(int staffId, CancellationToken cancellationToken = default)
    {
        if (staffId <= 0) return false;
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await GetAdministratorStatusAsync(db, staffId, cancellationToken) == true;
    }

    public async Task<bool> HasPermissionAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var isAdministrator = await GetAdministratorStatusAsync(db, staffId, cancellationToken);
        if (isAdministrator is null or true) return isAdministrator == true;
        if (ExternalReviewRules.IsProjectManagerPermission(permissionKey) &&
            await db.TeamMembers.AsNoTracking().AnyAsync(m => m.StaffId == staffId && m.IsCurrent &&
                m.Role.Name == ExternalReviewRules.ProjectManagerRole &&
                (!targetTeamId.HasValue || m.TeamId == targetTeamId.Value), cancellationToken)) return true;
        // The role and team must come from the same current membership.
        return await db.RoleTeamPermissions.AsNoTracking()
            .AnyAsync(x => (!targetTeamId.HasValue || x.TeamId == targetTeamId.Value) &&
                x.Permission.Key == permissionKey && db.TeamMembers.Any(m =>
                    m.StaffId == staffId && m.IsCurrent && m.TeamId == x.TeamId && m.RoleId == x.RoleId), cancellationToken);
    }

    // Null distinguishes missing staff from ordinary members, so callers can
    // deny unknown actors before evaluating grants. Reuse the caller's context
    // to keep the lookup server-side without an extra query or connection.
    private static Task<bool?> GetAdministratorStatusAsync(ApplicationDbContext db, int staffId, CancellationToken cancellationToken) =>
        db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
            .Select(staff => (bool?)(staff.StaffId == "Admin001" ||
                staff.TeamMemberships.Any(member => member.IsCurrent && member.Role.Name == "Administrator")))
            .SingleOrDefaultAsync(cancellationToken);
}
