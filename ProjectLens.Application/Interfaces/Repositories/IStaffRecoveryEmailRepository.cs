using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Repositories;

public interface IStaffRecoveryEmailRepository
{
    Task<StaffRecoveryEmail?> GetAsync(int staffId, CancellationToken cancellationToken = default);
    Task<StaffRecoveryEmailSaveResult> SaveAsync(int staffId, string? companyEmail, int expectedVersion,
        CancellationToken cancellationToken = default);
}
