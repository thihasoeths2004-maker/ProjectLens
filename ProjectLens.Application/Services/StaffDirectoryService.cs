using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Application.Validators;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Application.Services;

public sealed class StaffDirectoryService(
    IStaffDirectoryRepository repository,
    StaffRegistrationValidator validator,
    IStaffManagementAuthorization authorization) : IStaffDirectoryService
{
    public Task<List<StaffDirectoryItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(cancellationToken);

    public Task<List<StaffDirectoryItem>> GetByTeamAsync(int teamId, CancellationToken cancellationToken = default) =>
        repository.GetByTeamAsync(teamId, cancellationToken);

    public Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default) =>
        repository.GetTeamsAsync(cancellationToken);

    public Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default) =>
        repository.GetRolesAsync(cancellationToken);

    public Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default) =>
        repository.GetDepartmentsAsync(cancellationToken);

    public async Task<StaffDirectoryItem?> UpdateAsync(
        int staffId, StaffUpdateRequest request, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(staffId, request.TeamId, request.RoleId,
            request.EmployeeId, cancellationToken);
        var validation = validator.Validate(
            new StaffRegistrationRequest(request.Name, request.EmployeeId, request.Nrc, request.DateOfBirth,
                request.JoinDate, request.DepartmentId, request.TeamId, request.RoleId),
            new HashSet<int> { request.DepartmentId },
            new HashSet<int> { request.TeamId },
            new HashSet<int> { request.RoleId });
        if (!validation.IsValid)
            throw new ArgumentException(string.Join(" ", validation.Errors));

        await repository.UpdateAsync(staffId, request, cancellationToken);
        return await repository.GetByIdAsync(staffId, cancellationToken);
    }

    public async Task<string?> DeleteAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(staffId, cancellationToken: cancellationToken);
        return await repository.DeleteAsync(staffId, cancellationToken);
    }
}
