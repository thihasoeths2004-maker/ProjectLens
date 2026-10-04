using ProjectLens.Application.Models;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces;

public interface IStaffRegistrationService
{
    Task<List<Team>> GetTeamsAsync(CancellationToken cancellationToken = default);
    Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<List<Department>> GetDepartmentsAsync(CancellationToken cancellationToken = default);
    RegistrationValidationResult Validate(StaffRegistrationRequest request, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds);
    Task<StaffRegistrationResult> RegisterAsync(StaffRegistrationRequest request, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, ExistingStaffRegistration>> GetExistingStaffAsync(IEnumerable<string> employeeIds, CancellationToken cancellationToken = default);
    Task<StaffImportResult> ImportAsync(IEnumerable<StaffRegistrationRequest> rows, IReadOnlySet<int> departmentIds, IReadOnlySet<int> teamIds, IReadOnlySet<int> roleIds, CancellationToken cancellationToken = default);
}
