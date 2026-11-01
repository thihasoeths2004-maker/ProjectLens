using ProjectLens.Shared.DTOs;

using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Interfaces.Services;

public interface IAuditLogService
{
    Task<List<AuditLogResponseDto>> GetProjectHistoryAsync(
        int projectId,
        int skip = 0,
        int take = 50,
        AuditHistoryCategory category = AuditHistoryCategory.All,
        AuditHistoryAction action = AuditHistoryAction.All);

    Task<List<AuditLogResponseDto>> GetEntityHistoryAsync(
        string entityName,
        int entityId,
        int skip = 0,
        int take = 50);
}
