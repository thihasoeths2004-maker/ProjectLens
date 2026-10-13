namespace ProjectLens.Application.Interfaces.Services;

public interface IStaffManagementAuthorization
{
    Task<bool> CanManageAsync(int? staffId = null, int? teamId = null,
        CancellationToken cancellationToken = default);
    Task EnsureCanManageAsync(int? staffId = null, int? teamId = null, int? roleId = null,
        string? employeeId = null, CancellationToken cancellationToken = default);
}
