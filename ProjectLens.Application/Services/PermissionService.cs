using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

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
        var actor = await db.Staffs.AsNoTracking().Where(x => x.Id == actorStaffId)
            .Select(x => new { x.StaffId, IsAdmin = x.StaffId == "Admin001" || x.TeamMemberships.Any(m => m.IsCurrent && m.Role.Name == "Administrator") })
            .SingleOrDefaultAsync(cancellationToken);
        if (actor is null || !actor.IsAdmin) throw new UnauthorizedAccessException("Only an Administrator can manage permissions.");
        if (!await db.Roles.AnyAsync(x => x.Id == roleId, cancellationToken)) throw new ArgumentException("The selected role is invalid.", nameof(roleId));
        if (await db.Teams.CountAsync(x => teamSet.Contains(x.Id), cancellationToken) != teamSet.Count) throw new ArgumentException("One or more selected teams are invalid.", nameof(teamIds));
        var permissionIds = selections.Keys.ToHashSet();
        if (await db.Permissions.CountAsync(x => permissionIds.Contains(x.Id), cancellationToken) != permissionIds.Count) throw new ArgumentException("One or more selected permissions are invalid.", nameof(selections));

        var existing = await db.RoleTeamPermissions.Where(x => x.RoleId == roleId && teamSet.Contains(x.TeamId)).ToListAsync(cancellationToken);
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

    public async Task<bool> HasPermissionAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var staff = await db.Staffs.AsNoTracking().Where(x => x.Id == staffId)
            .Select(x => new { x.StaffId, IsAdmin = x.StaffId == "Admin001" || x.TeamMemberships.Any(m => m.IsCurrent && m.Role.Name == "Administrator"), Memberships = x.TeamMemberships.Where(m => m.IsCurrent).Select(m => new { m.TeamId, m.RoleId }) })
            .SingleOrDefaultAsync(cancellationToken);
        if (staff is null || staff.IsAdmin) return staff?.IsAdmin == true;
        var memberships = staff.Memberships.AsEnumerable();
        if (targetTeamId.HasValue) memberships = memberships.Where(x => x.TeamId == targetTeamId.Value);
        var roleIds = memberships.Select(x => x.RoleId).ToHashSet();
        var teamIds = memberships.Select(x => x.TeamId).ToHashSet();
        return roleIds.Count > 0 && await db.RoleTeamPermissions.AsNoTracking()
            .AnyAsync(x => teamIds.Contains(x.TeamId) && roleIds.Contains(x.RoleId) && x.Permission.Key == permissionKey, cancellationToken);
    }
}
