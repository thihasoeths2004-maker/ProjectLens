using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Application.Validators;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Services;

public sealed class StaffDirectoryService(
    IStaffDirectoryRepository repository,
    StaffRegistrationValidator validator) : IStaffDirectoryService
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

    public Task<string?> DeleteAsync(int staffId, CancellationToken cancellationToken = default) =>
        repository.DeleteAsync(staffId, cancellationToken);
}
