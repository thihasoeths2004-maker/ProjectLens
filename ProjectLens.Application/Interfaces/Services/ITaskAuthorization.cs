using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Interfaces.Services;

public sealed record TaskPermissionSet(bool View, bool Create, bool Edit, bool Delete, bool Export, bool Progress = false, bool PlanningOnly = false, string? ReadOnlyReason = null)
{
    public static TaskPermissionSet None { get; } = new(false, false, false, false, false);
}

public interface ITaskAuthorization
{
    // A null team means a database-verified administrator; denied users throw.
    Task<int?> GetProjectSelectionTeamAsync();
    Task<TaskPermissionSet> GetTeamPermissionsAsync(int teamId);
    Task<TaskPermissionSet> GetPermissionsAsync(int projectId);
    Task<TaskMutationScope> GetMutationScopeAsync(int projectId);
    Task<TaskMutationScope> GetMutationScopeAsync(ApplicationDbContext db, int projectId) =>
        throw new NotSupportedException("Transactional task authorization is required for this mutation.");
    Task<ProjectLens.Shared.DTOs.WBSRowAccessDTO> GetRowAccessAsync(int projectId, int taskId);
    Task EnsureTeamPermissionAsync(int teamId, string permissionKey);
    Task EnsurePermissionAsync(int projectId, string permissionKey);
}
