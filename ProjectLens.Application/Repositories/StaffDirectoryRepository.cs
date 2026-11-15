using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Shared.Constants;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces;

namespace ProjectLens.Infrastructure.Repositories;

public sealed class StaffDirectoryRepository(IDbContextFactory<ApplicationDbContext> contextFactory)
    : IStaffDirectoryRepository
{
    public async Task<List<StaffDirectoryItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await Project(db.Staffs.AsNoTracking().OrderBy(staff => staff.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<StaffDirectoryItem>> GetByTeamAsync(
        int teamId, bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Staffs.AsNoTracking()
            .Where(staff => staff.TeamMemberships.Any(member => member.IsCurrent && member.TeamId == teamId) ||
                (includeInactive && !staff.TeamMemberships.Any(member => member.IsCurrent) &&
                    staff.TeamMemberships.Any(member => member.TeamId == teamId &&
                        member.EndDate == staff.TeamMemberships.Max(previous => previous.EndDate))))
            .OrderBy(staff => staff.Name);
        return await Project(query).ToListAsync(cancellationToken);
    }

    public async Task<StaffDirectoryItem?> GetByIdAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await Project(db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Teams.AsNoTracking().OrderBy(team => team.Name).ToListAsync(cancellationToken);
    }

    public async Task<StaffManagementScope?> GetManagementScopeAsync(
        int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().Where(x => x.Id == staffId)
            .Select(x => new StaffManagementScope(x.StaffId,
                x.StaffId == "Admin001" || x.TeamMemberships.Any(m => m.IsCurrent && m.Role.Name == "Administrator"),
                x.TeamMemberships.Where(m => m.IsCurrent || (!x.TeamMemberships.Any(current => current.IsCurrent) &&
                    m.EndDate == x.TeamMemberships.Max(previous => previous.EndDate))).Select(m => m.TeamId).ToList(),
                x.TeamMemberships.Where(m => m.IsCurrent).OrderByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id)
                    .Select(m => (int?)m.TeamId).FirstOrDefault(),
                x.TeamMemberships.Where(m => m.IsCurrent).OrderByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id)
                    .Select(m => (int?)m.RoleId).FirstOrDefault(),
                x.TeamMemberships.Any(m => m.IsCurrent) ? StaffMembershipStatus.Active :
                    x.TeamMemberships.Any() ? StaffMembershipStatus.Inactive : StaffMembershipStatus.Unassigned))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Roles.AsNoTracking().OrderBy(role => role.Name).ToListAsync(cancellationToken);
    }

    public async Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Departments.AsNoTracking().OrderBy(department => department.Name).ToListAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(int staffId, StaffUpdateRequest request, CancellationToken cancellationToken = default)
    {
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var staff = await db.Staffs.Include(x => x.TeamMemberships)
                .SingleAsync(x => x.Id == staffId, cancellationToken);
            var isInactive = staff.TeamMemberships.Count > 0 && !staff.TeamMemberships.Any(m => m.IsCurrent);
            if (isInactive != request.PreserveMembership)
                throw new InvalidOperationException("This employee's status changed. Refresh the directory before editing.");
            var employeeId = Normalize(request.EmployeeId);
            var nrc = Normalize(request.Nrc);
            var companyEmail = CompanyEmailRules.Normalize(request.CompanyEmail);
            if (await db.Staffs.AnyAsync(x => x.Id != staffId &&
                (x.StaffId.ToUpper() == employeeId || (nrc != "" && x.NRC != null && x.NRC.ToUpper() == nrc) ||
                 (companyEmail != null && x.CompanyEmail == companyEmail)), cancellationToken))
                return false;

            await EnsureReferencesExistAsync(db, request.TeamId, request.RoleId, cancellationToken);
            staff.Name = request.Name.Trim();
            staff.StaffId = request.EmployeeId.Trim();
            staff.NRC = string.IsNullOrWhiteSpace(request.Nrc) ? null : request.Nrc.Trim();
            staff.CompanyEmail = companyEmail;
            staff.BtithDay = request.DateOfBirth?.Date;
            staff.JoinDate = request.JoinDate!.Value.Date;

            var membership = staff.TeamMemberships.Where(x => x.IsCurrent)
                .OrderByDescending(x => x.AssignedDate).ThenByDescending(x => x.Id).FirstOrDefault();
            if (staff.TeamMemberships.Count == 0)
                db.TeamMembers.Add(new TeamMember
                {
                    StaffId = staff.Id, TeamId = request.TeamId, RoleId = request.RoleId,
                    StartDate = request.JoinDate.Value.Date, IsCurrent = true
                });
            else if (membership is not null)
            {
                membership.TeamId = request.TeamId;
                membership.RoleId = request.RoleId;
                membership.StartDate = request.JoinDate.Value.Date;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    public Task DeactivateAsync(int staffId, CancellationToken cancellationToken = default) =>
        ChangeMembershipAsync(staffId, null, cancellationToken);

    public Task ReactivateAsync(int staffId, StaffReactivationRequest request, CancellationToken cancellationToken = default) =>
        ChangeMembershipAsync(staffId, request, cancellationToken);

    private async Task ChangeMembershipAsync(int staffId, StaffReactivationRequest? reactivation, CancellationToken cancellationToken)
    {
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var staff = await db.Staffs.Include(x => x.TeamMemberships).SingleOrDefaultAsync(x => x.Id == staffId, cancellationToken)
                ?? throw new InvalidOperationException("The employee no longer exists.");
            if (IsProtectedAccount(staff))
                throw new InvalidOperationException("The built-in administrator account is protected.");
            if (staff.TeamMemberships.Count == 0)
                throw new InvalidOperationException("This employee has no team membership.");

            var current = staff.TeamMemberships.Where(m => m.IsCurrent).ToList();
            var now = DateTime.UtcNow;
            if (reactivation is null)
            {
                if (current.Count == 0) return;
                foreach (var membership in current)
                {
                    membership.IsCurrent = false;
                    membership.EndDate = now;
                }
            }
            else
            {
                if (current.Count > 0)
                {
                    if (current.Count == 1 && current[0].TeamId == reactivation.TeamId && current[0].RoleId == reactivation.RoleId)
                        return;
                    throw new InvalidOperationException("This employee is already active. Refresh the directory.");
                }

                await EnsureReferencesExistAsync(db, reactivation.TeamId, reactivation.RoleId, cancellationToken);
                var membership = staff.TeamMemberships
                    .Where(m => m.TeamId == reactivation.TeamId && m.RoleId == reactivation.RoleId)
                    .OrderByDescending(m => m.EndDate).ThenByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id)
                    .FirstOrDefault();
                if (membership is null)
                {
                    membership = new TeamMember
                    {
                        StaffId = staff.Id, TeamId = reactivation.TeamId, RoleId = reactivation.RoleId, StartDate = now.Date
                    };
                    db.TeamMembers.Add(membership);
                }
                membership.IsCurrent = true;
                membership.AssignedDate = now;
                membership.EndDate = null;
            }

            staff.AuthenticationVersion++;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    public async Task<string?> GetPermanentDeleteBlockReasonAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var staff = await db.Staffs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == staffId, cancellationToken);
        return staff is null ? "The employee no longer exists." : await GetDeleteBlockReasonAsync(db, staff, cancellationToken);
    }

    public async Task<string?> DeleteAsync(int staffId, string confirmation, CancellationToken cancellationToken = default)
    {
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var staff = await db.Staffs.SingleOrDefaultAsync(x => x.Id == staffId, cancellationToken);
            if (staff is null) return null;
            if (!string.Equals(staff.StaffId, confirmation.Trim(), StringComparison.Ordinal))
                throw new ArgumentException("Enter the employee ID exactly as shown.");
            var block = await GetDeleteBlockReasonAsync(db, staff, cancellationToken);
            if (block is not null) throw new InvalidOperationException(block);

            db.RoleTeamPermissions.RemoveRange(await db.RoleTeamPermissions.Where(g => g.StaffId == staffId).ToListAsync(cancellationToken));
            db.Staffs.Remove(staff);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return staff.PhotoUrl;
        });
    }

    private static async Task<string?> GetDeleteBlockReasonAsync(ApplicationDbContext db, Staff staff, CancellationToken cancellationToken)
    {
        if (IsProtectedAccount(staff)) return "The built-in administrator account is protected.";
        var staffId = staff.Id;
        if (await db.TeamMembers.AnyAsync(m => m.StaffId == staffId && m.IsCurrent, cancellationToken))
            return "Deactivate this employee before permanently deleting their record.";
        if (await db.MemberAssignedProjects.AnyAsync(m => m.StaffId == staffId || m.AssignedById == staffId, cancellationToken) ||
            await db.TaskDetails.AnyAsync(t => t.StaffId == staffId || t.InternalReviewerId == staffId, cancellationToken) ||
            await db.ExternalReviews.AnyAsync(r => r.CreatedById == staffId || r.UpdatedById == staffId, cancellationToken))
            return "This employee has linked project, task, or review history. Keep their record to preserve that history.";
        return null;
    }

    private static bool IsProtectedAccount(Staff staff) =>
        string.Equals(staff.StaffId, "Admin001", StringComparison.OrdinalIgnoreCase);

    private static IQueryable<StaffDirectoryItem> Project(IQueryable<Staff> query) =>
        query.Select(staff => new
        {
            Staff = staff,
            Membership = staff.TeamMemberships.OrderByDescending(x => x.IsCurrent).ThenByDescending(x => x.EndDate)
                .ThenByDescending(x => x.AssignedDate).ThenByDescending(x => x.Id)
                .Select(x => new { x.TeamId, x.RoleId, x.IsCurrent, Team = x.Team.Name, x.Team.DepartmentId,
                    Department = x.Team.Department.Name, Role = x.Role.Name }).FirstOrDefault()
        }).Select(x => new StaffDirectoryItem(
            x.Staff.Id, x.Staff.Name, x.Staff.StaffId, x.Staff.NRC, x.Staff.CompanyEmail, x.Staff.BtithDay, x.Staff.JoinDate,
            x.Membership == null ? 0 : x.Membership.DepartmentId, x.Membership == null ? "Unassigned" : x.Membership.Department,
            x.Membership == null ? null : x.Membership.TeamId, x.Membership == null ? "Unassigned" : x.Membership.Team,
            x.Membership == null ? null : x.Membership.RoleId, x.Membership == null ? "Unassigned" : x.Membership.Role, x.Staff.PhotoUrl,
            x.Membership == null ? StaffMembershipStatus.Unassigned :
                x.Membership.IsCurrent ? StaffMembershipStatus.Active : StaffMembershipStatus.Inactive));

    private static async Task EnsureReferencesExistAsync(
        ApplicationDbContext db, int teamId, int roleId, CancellationToken cancellationToken)
    {
        if (!await db.Teams.AnyAsync(x => x.Id == teamId, cancellationToken))
            throw new InvalidOperationException($"Team ID {teamId} does not exist.");
        if (!await db.Roles.AnyAsync(x => x.Id == roleId, cancellationToken))
            throw new InvalidOperationException($"Role ID {roleId} does not exist.");
    }

    private static string Normalize(string? value) => value?.Trim().ToUpperInvariant() ?? string.Empty;
}
