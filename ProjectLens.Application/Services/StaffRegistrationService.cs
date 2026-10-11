using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Application.Validators;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Application.Services;

public sealed class StaffRegistrationService(IStaffRegistrationRepository repository, StaffRegistrationValidator validator,
    IStaffManagementAuthorization authorization) : IStaffRegistrationService
{
    public Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default) => repository.GetTeamsAsync(cancellationToken);
    public Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default) => repository.GetRolesAsync(cancellationToken);
    public Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default) => repository.GetDepartmentsAsync(cancellationToken);
    public RegistrationValidationResult Validate(StaffRegistrationRequest request, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds) => validator.Validate(request, departmentIds, teamIds, roleIds);
    public async Task<StaffRegistrationResult> RegisterAsync(StaffRegistrationRequest request, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(teamId: request.TeamId, roleId: request.RoleId,
            employeeId: request.EmployeeId, cancellationToken: cancellationToken);
        var validation = validator.Validate(request, departmentIds, teamIds, roleIds);
        if (!validation.IsValid) return new(false, false, string.Join(" ", validation.Errors));
        try { await repository.AddAsync(request, cancellationToken); return new(true, false); }
        catch (DuplicateStaffException) { return new(false, true, "Employee ID or NRC already exists."); }
    }
    public async Task<IReadOnlyDictionary<string, ExistingStaffRegistration>> GetExistingStaffAsync(IEnumerable<string> employeeIds, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(cancellationToken: cancellationToken);
        var existing = await repository.GetExistingStaffAsync(employeeIds, cancellationToken);
        foreach (var staff in existing.Values)
            await authorization.EnsureCanManageAsync(staff.Id, cancellationToken: cancellationToken);
        return existing;
    }
    public async Task<StaffImportResult> ImportAsync(IEnumerable<StaffRegistrationRequest> rows, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(cancellationToken: cancellationToken);
        var importRows = rows.ToList();
        var created = 0; var updated = 0; var skipped = 0; var invalid = 0;
        var existing = await repository.GetExistingStaffAsync(importRows.Select(x => x.EmployeeId), cancellationToken);
        // Authorize the full batch before writing so a forbidden row cannot partially import a file.
        foreach (var row in importRows)
        {
            if (!validator.Validate(row, departmentIds, teamIds, roleIds).IsValid) continue;
            var targetId = existing.TryGetValue(Normalize(row.EmployeeId), out var target) ? (int?)target.Id : null;
            await authorization.EnsureCanManageAsync(targetId, row.TeamId, row.RoleId, row.EmployeeId, cancellationToken);
        }
        foreach (var row in importRows)
        {
            var validation = validator.Validate(row, departmentIds, teamIds, roleIds);
            if (!validation.IsValid) { invalid++; continue; }
            if (existing.TryGetValue(Normalize(row.EmployeeId), out var staff))
            {
                if (HasChanges(staff, row))
                {
                    await authorization.EnsureCanManageAsync(staff.Id, row.TeamId, row.RoleId, row.EmployeeId, cancellationToken);
                    await repository.UpdateAsync(staff.Id, row, cancellationToken);
                    updated++;
                }
                else skipped++;
                continue;
            }
            var result = await RegisterAsync(row, departmentIds, teamIds, roleIds, cancellationToken);
            if (result.Created) created++; else if (result.Duplicate) skipped++; else invalid++;
        }
        return new() { Created = created, Updated = updated, Skipped = skipped, Invalid = invalid };
    }

    private static bool HasChanges(ExistingStaffRegistration staff, StaffRegistrationRequest row) =>
        !string.Equals(staff.Name.Trim(), row.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(staff.Nrc.Trim(), row.Nrc.Trim(), StringComparison.OrdinalIgnoreCase) ||
        staff.DateOfBirth.Date != row.DateOfBirth!.Value.Date || staff.JoinDate.Date != row.JoinDate!.Value.Date ||
        staff.DepartmentId != row.DepartmentId ||
        staff.TeamId != row.TeamId || staff.RoleId != row.RoleId;

    private static string Normalize(string? value) => value?.Trim().ToUpperInvariant() ?? string.Empty;

}
