using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Application.Validators;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class StaffDirectoryService(
    IStaffDirectoryRepository repository,
    StaffRegistrationValidator validator,
    IStaffManagementAuthorization authorization,
    ICurrentUserService currentUser,
    IPermissionService permissions) : IStaffDirectoryService
{
    public Task<List<StaffDirectoryItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(cancellationToken);

    public Task<List<StaffDirectoryItem>> GetByTeamAsync(int teamId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
        repository.GetByTeamAsync(teamId, includeInactive, cancellationToken);

    public Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default) =>
        repository.GetTeamsAsync(cancellationToken);

    public Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default) =>
        repository.GetRolesAsync(cancellationToken);

    public Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default) =>
        repository.GetDepartmentsAsync(cancellationToken);

    public async Task<StaffUpdateResult> UpdateAsync(
        int staffId, StaffUpdateRequest request, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(staffId, request.PreserveMembership ? null : request.TeamId,
            request.PreserveMembership ? null : request.RoleId,
            request.EmployeeId, cancellationToken);
        var validation = validator.Validate(
            new StaffRegistrationRequest(request.Name, request.EmployeeId, request.Nrc, request.CompanyEmail, request.DateOfBirth,
                request.JoinDate, request.TeamId, request.RoleId),
            new HashSet<int> { request.TeamId },
            new HashSet<int> { request.RoleId });
        if (!validation.IsValid)
            throw new ArgumentException(string.Join(" ", validation.Errors));

        if (!await repository.UpdateAsync(staffId, request, cancellationToken))
            return new(false, true, Error: "Employee ID and NRC must be unique.");
        return new(true, false, await repository.GetByIdAsync(staffId, cancellationToken));
    }

    public async Task DeactivateAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(staffId, cancellationToken: cancellationToken);
        if (await currentUser.GetUserIdAsync() == staffId)
            throw new InvalidOperationException("You cannot deactivate your own account.");
        await repository.DeactivateAsync(staffId, cancellationToken);
    }

    public async Task ReactivateAsync(int staffId, StaffReactivationRequest request, CancellationToken cancellationToken = default)
    {
        await authorization.EnsureCanManageAsync(staffId, request.TeamId, request.RoleId, cancellationToken: cancellationToken);
        await repository.ReactivateAsync(staffId, request, cancellationToken);
    }

    public async Task<string?> GetPermanentDeleteBlockReasonAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(cancellationToken);
        return await repository.GetPermanentDeleteBlockReasonAsync(staffId, cancellationToken);
    }

    public async Task<string?> DeleteAsync(int staffId, string confirmation, CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(cancellationToken);
        if (await currentUser.GetUserIdAsync() == staffId)
            throw new InvalidOperationException("You cannot delete your own account.");
        return await repository.DeleteAsync(staffId, confirmation, cancellationToken);
    }

    private async Task EnsureAdministratorAsync(CancellationToken cancellationToken)
    {
        if (!await currentUser.IsAuthenticatedAsync() || await currentUser.GetUserIdAsync() is not int actorId ||
            !await permissions.IsAdministratorAsync(actorId, cancellationToken))
            throw new UnauthorizedAccessException("Only an Administrator can permanently delete an employee.");
    }
}
