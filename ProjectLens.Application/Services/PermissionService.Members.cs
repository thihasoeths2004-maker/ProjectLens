using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Services;

public sealed partial class PermissionService
{
    private sealed record MemberTarget(int StaffId, int RoleId);
    // Creating/importing a project has no existing project scope to select.
    public static bool IsProjectFeature(string key) => (key.StartsWith("projects.", StringComparison.Ordinal) &&
        key != "projects.create") ||
        key.StartsWith("tasks.", StringComparison.Ordinal) || ExternalReviewRules.IsProjectManagerPermission(key);

    public async Task<bool> HasTeamPermissionAsync(int staffId, string permissionKey, int teamId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        if (await GetAdministratorStatusAsync(db, staffId, default) == true) return true;
        if (await MemberFeatureGrants(db).AnyAsync(g => g.StaffId == staffId && g.TeamId == teamId &&
            g.ProjectId == null && g.Permission.Key == permissionKey &&
            db.TeamMembers.Any(m => m.StaffId == staffId && m.IsCurrent && m.TeamId == teamId && m.RoleId == g.RoleId))) return true;
        return await EffectiveFeatureGrants(db).AnyAsync(g => g.TeamId == teamId && g.Permission.Key == permissionKey &&
            db.TeamMembers.Any(m => m.StaffId == staffId && m.IsCurrent && m.TeamId == teamId && m.RoleId == g.RoleId) &&
            (g.Role.Name == PermissionScope.ProjectManagerRole || !db.RoleTeamPermissions.Any(scope => scope.StaffId == staffId && scope.TeamId == teamId && scope.ProjectId == null && scope.Permission.Key == PermissionScope.ProjectAccess)));
    }

    private static async Task ValidateManagerAsync(ApplicationDbContext db, int actorId, int teamId)
    {
        if (await GetAdministratorStatusAsync(db, actorId, default) != false ||
            !await db.TeamMembers.AnyAsync(m => m.StaffId == actorId && m.TeamId == teamId && m.IsCurrent && m.Role.Name == PermissionScope.ProjectManagerRole) ||
            !await EffectiveFeatureGrants(db).AnyAsync(g => g.TeamId == teamId && g.Permission.Key == "permissions.manage" &&
                db.TeamMembers.Any(m => m.StaffId == actorId && m.IsCurrent && m.TeamId == teamId && m.RoleId == g.RoleId)))
            throw Denied();
    }

    private static IQueryable<TeamMember> EligibleMembers(ApplicationDbContext db, int actorId, int teamId) =>
        db.TeamMembers.AsNoTracking().Where(m => m.TeamId == teamId && m.IsCurrent && m.StaffId != actorId &&
            m.Staff.StaffId != "Admin001" && !m.Staff.TeamMemberships.Any(other => other.IsCurrent &&
                (other.Role.Name == PermissionScope.AdministratorRole || (other.TeamId == teamId && other.Role.Name == PermissionScope.ProjectManagerRole))));

    private static async Task<List<MemberTarget>> ValidateTargetsAsync(ApplicationDbContext db, int actorId, int teamId, IReadOnlyCollection<int> memberIds)
    {
        await ValidateManagerAsync(db, actorId, teamId);
        var ids = memberIds.ToHashSet();
        if (ids.Count == 0) throw new ArgumentException("Select at least one team member.");
        var memberships = await EligibleMembers(db, actorId, teamId).Where(m => ids.Contains(m.StaffId))
            .OrderByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id).Select(m => new { m.StaffId, m.RoleId }).ToListAsync();
        var targets = memberships.GroupBy(m => m.StaffId).Select(g => new MemberTarget(g.Key, g.First().RoleId)).ToList();
        if (targets.Count != ids.Count) throw new UnauthorizedAccessException("Select current members of your locked team. Administrator, Project Manager and your own account are protected.");
        return targets;
    }

    private static IQueryable<Project> SharedAssignedProjects(ApplicationDbContext db, int teamId, HashSet<int> memberIds)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return db.Projects.AsNoTracking().Where(p => p.TeamId == teamId && memberIds.Count > 0 &&
            db.MemberAssignedProjects.Where(a => a.ProjectId == p.Id && memberIds.Contains(a.StaffId) &&
                a.IsCurrent && a.StartDate <= today && a.EndDate == null).Select(a => a.StaffId).Distinct().Count() == memberIds.Count);
    }

    private static async Task ValidateProjectsAsync(ApplicationDbContext db, int actorId, int teamId, HashSet<int> members, HashSet<int> projects)
    {
        if (projects.Count == 0) return;
        if (!await EffectiveFeatureGrants(db).AnyAsync(g => g.TeamId == teamId && g.Permission.Key == "projects.view" &&
                db.TeamMembers.Any(m => m.StaffId == actorId && m.IsCurrent && m.TeamId == teamId && m.RoleId == g.RoleId)) ||
            await SharedAssignedProjects(db, teamId, members).CountAsync(p => projects.Contains(p.Id)) != projects.Count)
            throw new UnauthorizedAccessException("Every selected project must belong to this team and be currently assigned to every selected member.");
    }

    public async Task<IReadOnlyList<PermissionMemberDto>> GetDelegatableMembersAsync(int actorId, int teamId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        await ValidateManagerAsync(db, actorId, teamId);
        var members = await EligibleMembers(db, actorId, teamId).Select(m => new { Id = m.StaffId, Name = m.Staff.Name })
            .Distinct().OrderBy(m => m.Name).ToArrayAsync();
        return members.Select(m => new PermissionMemberDto(m.Id, m.Name)).ToArray();
    }

    public async Task<IReadOnlyList<PermissionProjectDto>> GetMemberProjectsAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        await ValidateTargetsAsync(db, actorId, teamId, memberIds);
        return await SharedAssignedProjects(db, teamId, memberIds.ToHashSet()).OrderBy(p => p.Name)
            .Select(p => new PermissionProjectDto(p.Id, p.Name, p.IsActive)).ToArrayAsync();
    }

    public async Task<IReadOnlyList<PermissionSelectionDto>> GetMemberSelectionAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var targets = await ValidateTargetsAsync(db, actorId, teamId, memberIds);
        var members = memberIds.ToHashSet(); var projects = projectIds.ToHashSet();
        await ValidateProjectsAsync(db, actorId, teamId, members, projects);
        var rows = await db.RoleTeamPermissions.AsNoTracking().Where(g => g.TeamId == teamId && g.StaffId != null &&
            members.Contains(g.StaffId.Value) && (g.ProjectId == null || projects.Contains(g.ProjectId.Value))).ToListAsync();
        rows = rows.Where(g => targets.Any(t => t.StaffId == g.StaffId && t.RoleId == g.RoleId)).ToList();
        var definitions = await GetPermissionsAsync();
        return definitions.Select(p =>
        {
            var isProject = IsProjectFeature(p.Key);
            var expected = targets.Count * (isProject ? projects.Count : 1);
            var count = rows.Where(g => g.PermissionId == p.Id && (isProject ? g.ProjectId != null : g.ProjectId == null)).Count();
            return new PermissionSelectionDto(p.Id, count == 0 || expected == 0 ? false : count == expected ? true : null);
        }).ToArray();
    }

    public async Task SaveMemberPermissionsAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds, IReadOnlyDictionary<int, bool?> selections)
    {
        await using var strategyDb = await contextFactory.CreateDbContextAsync();
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var targets = await ValidateTargetsAsync(db, actorId, teamId, memberIds);
            var members = memberIds.ToHashSet(); var projects = projectIds.ToHashSet();
            await ValidateProjectsAsync(db, actorId, teamId, members, projects);
            var allowedIds = await EffectiveFeatureGrants(db).Where(g => g.TeamId == teamId &&
                (g.Permission.Module != "Configuration" || g.Permission.Key == "externalreviews.setup") &&
                g.Permission.Key != "permissions.manage" && g.Permission.Key != "holidays.manage" && !g.Permission.Key.StartsWith("organization.") &&
                db.TeamMembers.Any(m => m.StaffId == actorId && m.IsCurrent && m.TeamId == teamId && m.RoleId == g.RoleId) &&
                db.RoleTeamPermissions.Any(parent => parent.StaffId == null && parent.ProjectId == null && !parent.IsDelegated &&
                    parent.TeamId == teamId && parent.Role.Name == PermissionScope.ProjectManagerRole && parent.PermissionId == g.PermissionId))
                .Select(g => g.PermissionId).Distinct().ToArrayAsync();
            if (selections.Keys.Any(id => !allowedIds.Contains(id))) throw Denied();
            var definitions = await db.Permissions.Where(p => selections.Keys.Contains(p.Id)).ToListAsync();
            if (projects.Count == 0 && definitions.Any(p => IsProjectFeature(p.Key))) throw new ArgumentException("Select a project before editing project feature permissions.");
            var markerId = await db.Permissions.Where(p => p.Key == PermissionScope.ProjectAccess).Select(p => p.Id).SingleAsync();
            var rows = await db.RoleTeamPermissions.Where(g => g.TeamId == teamId && g.StaffId != null && members.Contains(g.StaffId.Value)).ToListAsync();
            foreach (var target in targets)
            {
                // A recipient scope marker prevents inherited role features and staffing assignments
                // from silently authorizing other projects after explicit member configuration.
                if (!rows.Any(g => g.StaffId == target.StaffId && g.RoleId == target.RoleId && g.ProjectId == null && g.PermissionId == markerId))
                    db.RoleTeamPermissions.Add(NewGrant(target, markerId, null));
                foreach (var definition in definitions)
                {
                    var value = selections[definition.Id];
                    if (value is null) continue;
                    IEnumerable<int?> scopes = IsProjectFeature(definition.Key) ? projects.Select(p => (int?)p) : new int?[] { null };
                    foreach (var project in scopes)
                    {
                        var existing = rows.Where(g => g.StaffId == target.StaffId && g.RoleId == target.RoleId && g.PermissionId == definition.Id && g.ProjectId == project).ToList();
                        if (value == false) db.RoleTeamPermissions.RemoveRange(existing);
                        else if (existing.Count == 0) db.RoleTeamPermissions.Add(NewGrant(target, definition.Id, project));
                    }
                }
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            RoleTeamPermission NewGrant(MemberTarget target, int permissionId, int? project) => new()
            { StaffId = target.StaffId, RoleId = target.RoleId, TeamId = teamId, PermissionId = permissionId,
                ProjectId = project, IsDelegated = true, AssignedByStaffId = actorId, AssignedAtUtc = DateTime.UtcNow };
        });
    }

    private static IQueryable<RoleTeamPermission> MemberFeatureGrants(ApplicationDbContext db) => db.RoleTeamPermissions.AsNoTracking().Where(g =>
        g.StaffId != null && g.Permission.Key != PermissionScope.ProjectAccess && (!g.IsDelegated ||
            db.RoleTeamPermissions.Any(parent => parent.StaffId == null && parent.ProjectId == null && !parent.IsDelegated &&
                parent.TeamId == g.TeamId && parent.PermissionId == g.PermissionId && parent.Role.Name == PermissionScope.ProjectManagerRole)));

    private static IQueryable<Project> MemberProjects(ApplicationDbContext db, int staffId, string key, DateOnly today)
    {
        var features = MemberFeatureGrants(db);
        var task = key.StartsWith("tasks.", StringComparison.Ordinal);
        var review = ExternalReviewRules.IsProjectManagerPermission(key);
        var requiresProjectView = key is "projects.edit" or "projects.archive" || ProjectDetailPermissions.IsSection(key);
        return db.Projects.AsNoTracking().Where(p =>
            db.RoleTeamPermissions.Any(parent => parent.StaffId == null && parent.ProjectId == null && !parent.IsDelegated && parent.TeamId == p.TeamId &&
                parent.Role.Name == PermissionScope.ProjectManagerRole && parent.Permission.Key == "projects.view") &&
            db.MemberAssignedProjects.Any(a => a.StaffId == staffId && a.ProjectId == p.Id && a.IsCurrent && a.StartDate <= today && a.EndDate == null) &&
            db.TeamMembers.Any(m => m.StaffId == staffId && m.IsCurrent && m.TeamId == p.TeamId &&
                features.Any(g => g.StaffId == staffId && g.RoleId == m.RoleId && g.TeamId == p.TeamId && g.ProjectId == p.Id && g.Permission.Key == key) &&
                (!task || features.Any(g => g.StaffId == staffId && g.RoleId == m.RoleId && g.TeamId == p.TeamId && g.ProjectId == p.Id && g.Permission.Key == "tasks.view")) &&
                (!review || features.Any(g => g.StaffId == staffId && g.RoleId == m.RoleId && g.TeamId == p.TeamId && g.ProjectId == p.Id && g.Permission.Key == ExternalReviewRules.View)) &&
                (!requiresProjectView || features.Any(g => g.StaffId == staffId && g.RoleId == m.RoleId && g.TeamId == p.TeamId && g.ProjectId == p.Id && g.Permission.Key == "projects.view"))));
    }
}
