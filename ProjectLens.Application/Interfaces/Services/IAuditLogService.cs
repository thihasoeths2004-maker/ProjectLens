using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

public interface IAuditLogService
{
    Task<List<AuditLogResponseDto>> GetProjectHistoryAsync(
        int projectId,
        int skip = 0,
        int take = 50);

    Task<List<AuditLogResponseDto>> GetEntityHistoryAsync(
        string entityName,
        int entityId,
        int skip = 0,
        int take = 50);
}