using ProjectLens.Application.Models;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories;

public interface IStaffDirectoryRepository
{
    Task<List<StaffDirectoryItem>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<List<StaffDirectoryItem>> GetByTeamAsync(int teamId, bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<StaffDirectoryItem?> GetByIdAsync(int staffId, CancellationToken cancellationToken = default);
    Task<StaffManagementScope?> GetManagementScopeAsync(int staffId, CancellationToken cancellationToken = default);
    Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default);
    Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(int staffId, StaffUpdateRequest request, CancellationToken cancellationToken = default);
    Task DeactivateAsync(int staffId, CancellationToken cancellationToken = default);
    Task ReactivateAsync(int staffId, StaffReactivationRequest request, CancellationToken cancellationToken = default);
    Task<string?> GetPermanentDeleteBlockReasonAsync(int staffId, CancellationToken cancellationToken = default);
    Task<string?> DeleteAsync(int staffId, string confirmation, CancellationToken cancellationToken = default);
}

public sealed class DuplicateStaffDirectoryEntryException : Exception;
