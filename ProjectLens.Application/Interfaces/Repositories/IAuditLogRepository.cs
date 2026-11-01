using ProjectLens.Domain.Entities;

using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Interfaces.Repositories;

public interface IAuditLogRepository
{
    Task<List<AuditLog>> GetProjectHistoryAsync(
        int projectId,
        int skip,
        int take,
        AuditHistoryCategory category = AuditHistoryCategory.All,
        AuditHistoryAction action = AuditHistoryAction.All);

    Task<List<AuditLog>> GetEntityHistoryAsync(
        string entityName,
        int entityId,
        int skip,
        int take);

    Task<Dictionary<int, string>> GetStaffNamesAsync(
    IEnumerable<int> staffIds);

    Task<Dictionary<int, string>> GetPhaseMasterNamesAsync(
        IEnumerable<int> phaseMasterIds);

    Task<Dictionary<int, string>> GetAssignedMemberNamesAsync(
    IEnumerable<int> assignmentIds);
}
