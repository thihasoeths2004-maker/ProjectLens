using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Infrastructure.Repositories;

public sealed class StaffRegistrationRepository(IDbContextFactory<ApplicationDbContext> contextFactory) : IStaffRegistrationRepository
{
    public async Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Teams.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Roles.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Departments.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, ExistingStaffRegistration>> GetExistingStaffAsync(IEnumerable<string> employeeIds, CancellationToken cancellationToken = default)
    {
        var ids = employeeIds.Select(Normalize).Where(x => x.Length > 0).Distinct().ToList();
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var matches = await db.Staffs.AsNoTracking()
            .Where(x => ids.Contains(x.StaffId.ToUpper()))
            .Select(x => new ExistingStaffRegistration(x.Id, x.Name, x.StaffId, x.NRC, x.CompanyEmail, x.BtithDay, x.JoinDate,
                x.TeamMemberships.Where(m => m.IsCurrent).OrderByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id)
                    .Select(m => m.TeamId).FirstOrDefault(),
                x.TeamMemberships.Where(m => m.IsCurrent).OrderByDescending(m => m.AssignedDate).ThenByDescending(m => m.Id)
                    .Select(m => m.RoleId).FirstOrDefault(),
                x.TeamMemberships.Any() && !x.TeamMemberships.Any(m => m.IsCurrent)))
            .ToListAsync(cancellationToken);
        return matches.ToDictionary(x => Normalize(x.EmployeeId), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> AddAsync(StaffRegistrationRequest request, CancellationToken cancellationToken = default)
    {
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var companyEmail = CompanyEmailRules.Normalize(request.CompanyEmail);
            var nrc = string.IsNullOrWhiteSpace(request.Nrc) ? null : request.Nrc.Trim();

            if (await db.Staffs.AnyAsync(
                    x => x.StaffId.ToUpper() == Normalize(request.EmployeeId) ||
                         (nrc != null && x.NRC != null && x.NRC.ToUpper() == nrc.ToUpper()) ||
                         (companyEmail != null && x.CompanyEmail == companyEmail),
                    cancellationToken))
                return false;

            await EnsureReferencesExistAsync(db, request.TeamId, request.RoleId, cancellationToken);

            var staff = new Staff
            {
                StaffId = request.EmployeeId.Trim(),
                Name = request.Name.Trim(),
                CompanyEmail = companyEmail,
                Password = StaffPasswordHasher.Hash("Dir@123"),
                NRC = nrc,
                BtithDay = request.DateOfBirth?.Date,
                JoinDate = request.JoinDate!.Value.Date
            };
            db.Staffs.Add(staff);
            // Save Staff first so its generated primary key can be used explicitly by TeamMembers.
            await db.SaveChangesAsync(cancellationToken);

            db.TeamMembers.Add(new TeamMember
            {
                StaffId = staff.Id,
                TeamId = request.TeamId,
                RoleId = request.RoleId,
                StartDate = request.JoinDate.Value.Date,
                IsCurrent = true
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    //public async Task UpdateAsync(int staffId, StaffRegistrationRequest request, CancellationToken cancellationToken = default)
    //{
    //    await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
    //    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
    //    //var staff = await db.Staffs.Include(x => x.TeamMemberships).SingleAsync(x => x.Id == staffId, cancellationToken);

    //    var strategy = db.Database.CreateExecutionStrategy();

    //    await strategy.ExecuteAsync(async () =>
    //    {
    //        await using var transaction =
    //            await db.Database.BeginTransactionAsync(cancellationToken);

    //        var staff = await db.Staffs
    //            .Include(x => x.TeamMemberships)
    //            .SingleAsync(x => x.Id == staffId, cancellationToken);

    //        var employeeId = Normalize(request.EmployeeId);
    //        var nrc = Normalize(request.Nrc);

    //        var duplicateExists = await db.Staffs.AnyAsync(
    //            x => x.Id != staffId &&
    //                 (x.StaffId.ToUpper() == employeeId ||
    //                  x.NRC.ToUpper() == nrc),
    //            cancellationToken);

    //        if (duplicateExists)
    //        {
    //            throw new DuplicateStaffDirectoryEntryException();
    //        }

    //        if (await db.Staffs.AnyAsync(x => x.Id != staffId && x.NRC.ToUpper() == Normalize(request.Nrc), cancellationToken))
    //            throw new DuplicateStaffException();

    //        await EnsureReferencesExistAsync(db, request.TeamId, request.RoleId, cancellationToken);

    //        staff.Name = request.Name.Trim();
    //        staff.NRC = request.Nrc.Trim();
    //        staff.BtithDay = request.DateOfBirth!.Value.Date;
    //        staff.JoinDate = request.JoinDate!.Value.Date;
    //        staff.Department = request.Department.Trim();
    //        var membership = staff.TeamMemberships.FirstOrDefault(x => x.IsCurrent);
    //        if (membership is null)
    //            db.TeamMembers.Add(new TeamMember { StaffId = staff.Id, TeamId = request.TeamId, RoleId = request.RoleId, StartDate = request.JoinDate.Value.Date, IsCurrent = true });
    //        else
    //        {
    //            membership.TeamId = request.TeamId;
    //            membership.RoleId = request.RoleId;
    //            membership.StartDate = request.JoinDate.Value.Date;
    //        }
    //        await db.SaveChangesAsync(cancellationToken);
    //        await transaction.CommitAsync(cancellationToken);
    //    });
    //}

    public async Task<bool> UpdateAsync(
        int staffId, StaffRegistrationRequest request, CancellationToken cancellationToken = default)
    {
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var staff = await db.Staffs.Include(x => x.TeamMemberships).SingleAsync(x => x.Id == staffId, cancellationToken);
            var membership = staff.TeamMemberships.Where(x => x.IsCurrent)
                .OrderByDescending(x => x.AssignedDate).ThenByDescending(x => x.Id).FirstOrDefault();
            if (membership is null && staff.TeamMemberships.Count > 0) return false;

            var employeeId = Normalize(request.EmployeeId);
            var nrc = Normalize(request.Nrc);
            var companyEmail = CompanyEmailRules.Normalize(request.CompanyEmail);
            if (await db.Staffs.AnyAsync(x => x.Id != staffId &&
                (x.StaffId.ToUpper() == employeeId || (nrc != "" && x.NRC != null && x.NRC.ToUpper() == nrc) ||
                 (companyEmail != null && x.CompanyEmail == companyEmail)), cancellationToken))
                throw new DuplicateStaffException();

            await EnsureReferencesExistAsync(db, request.TeamId, request.RoleId, cancellationToken);
            staff.Name = request.Name.Trim();
            staff.StaffId = request.EmployeeId.Trim();
            // Imports without these optional fields preserve previously collected values.
            if (!string.IsNullOrWhiteSpace(request.Nrc)) staff.NRC = request.Nrc.Trim();
            // Older templates without an email preserve the existing address.
            if (companyEmail is not null) staff.CompanyEmail = companyEmail;
            if (request.DateOfBirth.HasValue) staff.BtithDay = request.DateOfBirth.Value.Date;
            staff.JoinDate = request.JoinDate!.Value.Date;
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

    private static async Task EnsureReferencesExistAsync(ApplicationDbContext db, int teamId, int roleId, CancellationToken cancellationToken)
    {
        if (!await db.Teams.AnyAsync(x => x.Id == teamId, cancellationToken))
            throw new InvalidOperationException($"Team ID {teamId} does not exist in the Teams table.");
        if (!await db.Roles.AnyAsync(x => x.Id == roleId, cancellationToken))
            throw new InvalidOperationException($"Role ID {roleId} does not exist in the Roles table.");
    }

    private static string Normalize(string? value) => value?.Trim().ToUpperInvariant() ?? string.Empty;
}
