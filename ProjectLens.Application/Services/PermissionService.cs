using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Services;

public sealed partial class PermissionService(IDbContextFactory<ApplicationDbContext> contextFactory, TimeProvider? clock = null) : IPermissionService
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
        // Retired definitions can remain in existing databases; keep them out of configuration.
        return await db.Permissions.AsNoTracking().Where(x => x.Key != PermissionScope.ProjectAccess && x.Key != "projects.manage" &&
                x.Key != "projects.reports" && x.Key != "projects.settings" && x.Key != "projects.import" && x.Key != "projects.tasks")
            .OrderBy(x => x.Module).ThenBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new PermissionDefinitionDto(x.Id, x.Key, x.Name, x.Module, x.Description, x.SortOrder))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PermissionSelectionDto>> GetSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds, CancellationToken cancellationToken = default)
    {
        var definitions = await GetPermissionsAsync(cancellationToken);
        var teamSet = teamIds.Distinct().ToHashSet();
        if (teamSet.Count == 0) return definitions.Select(x => new PermissionSelectionDto(x.Id, false)).ToArray();
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var selected = await db.RoleTeamPermissions.AsNoTracking()
            .Where(x => x.StaffId == null && x.ProjectId == null && x.RoleId == roleId && teamSet.Contains(x.TeamId))
            .GroupBy(x => x.PermissionId).Select(x => new { x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        return definitions.Select(x => new PermissionSelectionDto(x.Id,
            !selected.TryGetValue(x.Id, out var count) ? false : count == teamSet.Count ? true : null)).ToArray();
    }

    public async Task<IReadOnlyList<int>> GetProjectSelectionAsync(int roleId, int teamId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.RoleTeamPermissions.AsNoTracking()
            .Where(x => x.StaffId == null && x.RoleId == roleId && x.TeamId == teamId && x.ProjectId != null &&
                x.Permission.Key == PermissionScope.ProjectAccess && x.Project!.TeamId == teamId)
            .Select(x => x.ProjectId!.Value).ToListAsync(cancellationToken);
    }

    public Task SaveAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds,
        IReadOnlyDictionary<int, bool?> selections, CancellationToken cancellationToken = default) =>
        SaveConfigurationAsync(actorStaffId, roleId, teamIds, selections, null, cancellationToken);

    public async Task SaveConfigurationAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds,
        IReadOnlyDictionary<int, bool?> selections, IReadOnlyCollection<int>? projectIds, CancellationToken cancellationToken = default)
    {
        var teamSet = teamIds.Distinct().ToHashSet();
        if (teamSet.Count == 0) throw new ArgumentException("Select at least one team.", nameof(teamIds));
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            // Validate scope and write both grant types atomically, including against concurrent revocations.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var isAdministrator = await GetAdministratorStatusAsync(db, actorStaffId, cancellationToken);
            if (isAdministrator is null) throw Denied();
            var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == roleId, cancellationToken);
            if (role is null) throw new ArgumentException("The selected role is invalid.", nameof(roleId));
            if (await db.Teams.CountAsync(x => teamSet.Contains(x.Id), cancellationToken) != teamSet.Count)
                throw new ArgumentException("One or more selected teams are invalid.", nameof(teamIds));
            var permissionIds = selections.Keys.ToHashSet();
            if (await db.Permissions.CountAsync(x => permissionIds.Contains(x.Id) && x.Key != PermissionScope.ProjectAccess, cancellationToken) != permissionIds.Count)
                throw new ArgumentException("One or more selected feature permissions are invalid.", nameof(selections));

            if (isAdministrator != true) throw Denied();
            var existing = await db.RoleTeamPermissions
                .Where(x => x.StaffId == null && x.ProjectId == null && x.RoleId == roleId && teamSet.Contains(x.TeamId)).ToListAsync(cancellationToken);
            if (role.Name != PermissionScope.ProjectManagerRole || projectIds is not null) throw Denied();

            foreach (var selection in selections)
            {
                if (selection.Value is null) continue;
                var current = existing.Where(x => x.PermissionId == selection.Key).ToList();
                if (selection.Value == false) db.RoleTeamPermissions.RemoveRange(current);
                else
                    foreach (var teamId in teamSet.Except(current.Select(x => x.TeamId)))
                        db.RoleTeamPermissions.Add(new RoleTeamPermission { RoleId = roleId, TeamId = teamId,
                            PermissionId = selection.Key, IsDelegated = isAdministrator == false,
                            AssignedAtUtc = DateTime.UtcNow, AssignedByStaffId = actorStaffId });
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    public async Task<bool> IsAdministratorAsync(int staffId, CancellationToken cancellationToken = default)
    {
        if (staffId <= 0) return false;
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await GetAdministratorStatusAsync(db, staffId, cancellationToken) == true;
    }

    public async Task<bool> HasPermissionAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default)
    {
        if (permissionKey == PermissionScope.ProjectAccess) return false;
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var administrator = await GetAdministratorStatusAsync(db, staffId, cancellationToken);
        if (administrator is null or true) return administrator == true;
        // A navigation/team check for reviews means at least one authorized project,
        // never a fallback to broad recipient rows or an intrinsic manager privilege.
        if (ExternalReviewRules.IsProjectManagerPermission(permissionKey))
            return await AccessibleProjects(db, staffId, permissionKey)
                .AnyAsync(x => !targetTeamId.HasValue || x.TeamId == targetTeamId.Value, cancellationToken);
        if (IsProjectFeature(permissionKey) && await AccessibleProjects(db, staffId, permissionKey)
            .AnyAsync(x => !targetTeamId.HasValue || x.TeamId == targetTeamId.Value, cancellationToken)) return true;
        if (await MemberFeatureGrants(db).AnyAsync(x => x.StaffId == staffId && x.ProjectId == null &&
            (!targetTeamId.HasValue || x.TeamId == targetTeamId.Value) && x.Permission.Key == permissionKey &&
            db.TeamMembers.Any(m => m.StaffId == staffId && m.IsCurrent && m.TeamId == x.TeamId && m.RoleId == x.RoleId), cancellationToken)) return true;
        return await EffectiveFeatureGrants(db).Where(x => x.Role.Name == PermissionScope.ProjectManagerRole || !db.RoleTeamPermissions.Any(scope => scope.StaffId == staffId && scope.TeamId == x.TeamId && scope.ProjectId == null && scope.Permission.Key == PermissionScope.ProjectAccess)).AnyAsync(x => (!targetTeamId.HasValue || x.TeamId == targetTeamId.Value) &&
            x.Permission.Key == permissionKey && db.TeamMembers.Any(m => m.StaffId == staffId && m.IsCurrent &&
                m.TeamId == x.TeamId && m.RoleId == x.RoleId), cancellationToken);
    }

    public async Task<bool> HasProjectPermissionAsync(int staffId, string permissionKey, int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await HasProjectPermissionAsync(db, staffId, permissionKey, projectId, cancellationToken);
    }

    internal async Task<bool> HasProjectPermissionAsync(ApplicationDbContext db, int staffId, string permissionKey,
        int projectId, CancellationToken cancellationToken = default)
    {
        ValidateProjectFeature(permissionKey);
        if (await GetAdministratorStatusAsync(db, staffId, cancellationToken) == true)
            return await db.Projects.AnyAsync(x => x.Id == projectId, cancellationToken);
        return await AccessibleProjects(db, staffId, permissionKey).AnyAsync(x => x.Id == projectId, cancellationToken);
    }

    public async Task<IReadOnlyList<int>> GetAccessibleProjectIdsAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default)
    {
        ValidateProjectFeature(permissionKey);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = await GetAdministratorStatusAsync(db, staffId, cancellationToken) == true
            ? db.Projects.AsNoTracking() : AccessibleProjects(db, staffId, permissionKey);
        return await query.Where(x => !targetTeamId.HasValue || x.TeamId == targetTeamId.Value)
            .Select(x => x.Id).ToListAsync(cancellationToken);
    }

    private static IQueryable<RoleTeamPermission> EffectiveFeatureGrants(ApplicationDbContext db) =>
        db.RoleTeamPermissions.AsNoTracking().Where(x => x.StaffId == null && x.ProjectId == null && x.Permission.Key != PermissionScope.ProjectAccess &&
            (!x.IsDelegated || db.RoleTeamPermissions.Any(parent => parent.StaffId == null && parent.ProjectId == null && !parent.IsDelegated &&
                parent.TeamId == x.TeamId && parent.PermissionId == x.PermissionId && parent.Role.Name == PermissionScope.ProjectManagerRole)));

    private IQueryable<Project> AccessibleProjects(ApplicationDbContext db, int staffId, string key)
    {
        // Review project access and review writes use the same business date/clock.
        var today = ExternalReviewRules.IsProjectManagerPermission(key)
            ? ExternalReviewRules.Today((clock ?? TimeProvider.System).GetUtcNow()) : DateOnly.FromDateTime(DateTime.Today);
        var requiresTaskView = key.StartsWith("tasks.", StringComparison.Ordinal);
        var requiresProjectView = key is "projects.edit" or "projects.archive" || ProjectDetailPermissions.IsSection(key);
        var requiresReviewView = ExternalReviewRules.IsProjectManagerPermission(key);
        var features = EffectiveFeatureGrants(db);
        var legacy = db.Projects.AsNoTracking().Where(project =>
            (!db.RoleTeamPermissions.Any(scope => scope.StaffId == staffId && scope.TeamId == project.TeamId && scope.ProjectId == null && scope.Permission.Key == PermissionScope.ProjectAccess) || db.TeamMembers.Any(m => m.StaffId == staffId && m.TeamId == project.TeamId && m.IsCurrent && m.Role.Name == PermissionScope.ProjectManagerRole)) && db.TeamMembers.Any(member => member.StaffId == staffId &&
            member.IsCurrent && member.TeamId == project.TeamId &&
            features.Any(g => g.TeamId == member.TeamId && g.RoleId == member.RoleId && g.Permission.Key == key) &&
            (!requiresTaskView || features.Any(g => g.TeamId == member.TeamId && g.RoleId == member.RoleId && g.Permission.Key == "tasks.view")) &&
            (!requiresReviewView || features.Any(g => g.TeamId == member.TeamId && g.RoleId == member.RoleId && g.Permission.Key == ExternalReviewRules.View)) &&
            (!requiresReviewView || key == ExternalReviewRules.View || member.Role.Name == PermissionScope.ProjectManagerRole ||
                db.MemberAssignedProjects.Any(assignment => assignment.ProjectId == project.Id && assignment.StaffId == staffId &&
                    assignment.IsCurrent && assignment.StartDate <= today && assignment.EndDate == null)) &&
            (!requiresProjectView || features.Any(g => g.TeamId == member.TeamId && g.RoleId == member.RoleId && g.Permission.Key == "projects.view")) &&
            (member.Role.Name == PermissionScope.ProjectManagerRole ||
             db.RoleTeamPermissions.Any(access => access.StaffId == null && access.ProjectId == project.Id && access.TeamId == project.TeamId &&
                access.RoleId == member.RoleId && access.Permission.Key == PermissionScope.ProjectAccess &&
                (!access.IsDelegated || db.RoleTeamPermissions.Any(parent => parent.StaffId == null && parent.ProjectId == null && !parent.IsDelegated &&
                    parent.TeamId == project.TeamId && parent.Role.Name == PermissionScope.ProjectManagerRole && parent.Permission.Key == "projects.view"))) ||
             db.MemberAssignedProjects.Any(assignment => assignment.ProjectId == project.Id && assignment.StaffId == staffId &&
                assignment.IsCurrent && assignment.StartDate <= today && assignment.EndDate == null))));
        return legacy.Union(MemberProjects(db, staffId, key, today));
    }

    private static UnauthorizedAccessException Denied() => new(
        "Only Administrators can configure Project Manager grants. Project Managers may delegate eligible permissions and project access to other current member roles in their own team.");

    private static void ValidateProjectFeature(string key)
    {
        if (key is not ("projects.view" or "projects.edit" or "projects.archive" or "tasks.view" or "tasks.create" or "tasks.edit" or
            "tasks.delete" or "tasks.export" or "tasks.progress.view") && !ProjectDetailPermissions.IsSection(key) &&
            !ExternalReviewRules.IsProjectManagerPermission(key))
            throw new ArgumentException("Unknown project feature permission.", nameof(key));
    }

    internal static Task<bool?> GetAdministratorStatusAsync(ApplicationDbContext db, int staffId, CancellationToken cancellationToken) =>
        db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
            .Select(staff => (bool?)(staff.StaffId == "Admin001" || staff.TeamMemberships.Any(member =>
                member.IsCurrent && member.Role.Name == PermissionScope.AdministratorRole))).SingleOrDefaultAsync(cancellationToken);
}
