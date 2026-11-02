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
        int teamId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Staffs.AsNoTracking()
            .Where(staff => staff.TeamMemberships.Any(member => member.IsCurrent && member.TeamId == teamId))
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
                x.TeamMemberships.Where(m => m.IsCurrent).Select(m => m.TeamId).ToList(),
                x.TeamMemberships.Where(m => m.IsCurrent).Select(m => (int?)m.TeamId).FirstOrDefault(),
                x.TeamMemberships.Where(m => m.IsCurrent).Select(m => (int?)m.RoleId).FirstOrDefault()))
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
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var staff = await db.Staffs.Include(x => x.TeamMemberships)
                .SingleAsync(x => x.Id == staffId, cancellationToken);
            var employeeId = Normalize(request.EmployeeId);
            var nrc = Normalize(request.Nrc);
            var companyEmail = CompanyEmailRules.Normalize(request.CompanyEmail);
            if (await db.Staffs.AnyAsync(x => x.Id != staffId &&
                (x.StaffId.ToUpper() == employeeId || x.NRC.ToUpper() == nrc ||
                 (companyEmail != null && x.CompanyEmail == companyEmail)), cancellationToken))
                return false;

            await EnsureReferencesExistAsync(db, request.TeamId, request.RoleId, cancellationToken);
            staff.Name = request.Name.Trim();
            staff.StaffId = request.EmployeeId.Trim();
            staff.NRC = request.Nrc.Trim();
            staff.CompanyEmail = companyEmail;
            staff.BtithDay = request.DateOfBirth!.Value.Date;
            staff.JoinDate = request.JoinDate!.Value.Date;
            staff.PhotoUrl = request.PhotoUrl;

            var membership = staff.TeamMemberships.FirstOrDefault(x => x.IsCurrent);
            if (membership is null)
                db.TeamMembers.Add(new TeamMember
                {
                    StaffId = staff.Id, TeamId = request.TeamId, RoleId = request.RoleId,
                    StartDate = request.JoinDate.Value.Date, IsCurrent = true
                });
            else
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

    public async Task<string?> DeleteAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var staff = await db.Staffs.SingleOrDefaultAsync(x => x.Id == staffId, cancellationToken);
        if (staff is null) return null;
        var photoUrl = staff.PhotoUrl;
        db.RoleTeamPermissions.RemoveRange(await db.RoleTeamPermissions.Where(g => g.StaffId == staffId).ToListAsync(cancellationToken));
        db.Staffs.Remove(staff);
        await db.SaveChangesAsync(cancellationToken);
        return photoUrl;
    }

    private static IQueryable<StaffDirectoryItem> Project(IQueryable<Staff> query) =>
        query.Select(staff => new StaffDirectoryItem(
            staff.Id, staff.Name, staff.StaffId, staff.NRC, staff.CompanyEmail, staff.BtithDay, staff.JoinDate,
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => x.Team.DepartmentId).FirstOrDefault(),
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => x.Team.Department.Name).FirstOrDefault() ?? "Unassigned",
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => (int?)x.TeamId).FirstOrDefault(),
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => x.Team.Name).FirstOrDefault() ?? "Unassigned",
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => (int?)x.RoleId).FirstOrDefault(),
            staff.TeamMemberships.Where(x => x.IsCurrent).Select(x => x.Role.Name).FirstOrDefault() ?? "Unassigned",
            staff.PhotoUrl));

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
