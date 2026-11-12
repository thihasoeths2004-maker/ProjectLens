using ProjectLens.Application.Models;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories;

public interface IStaffRegistrationRepository
{
    Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default);
    Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, ExistingStaffRegistration>> GetExistingStaffAsync(IEnumerable<string> employeeIds, CancellationToken cancellationToken = default);
    Task<bool> AddAsync(StaffRegistrationRequest request, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(int staffId, StaffRegistrationRequest request, CancellationToken cancellationToken = default);
}

public sealed class DuplicateStaffException : Exception;
