using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Services;

public sealed record PermissionDefinitionDto(int Id, string Key, string Name, string Module, string Description, int SortOrder);
public sealed record PermissionSelectionDto(int PermissionId, bool? IsSelected);
public sealed record PermissionProjectDto(int Id, string Name, bool IsActive);
public sealed record PermissionMemberDto(int Id, string Name);

public interface IPermissionService
{
    Task<IReadOnlyList<PermissionMemberDto>> GetDelegatableMembersAsync(int actorId, int teamId);
    Task<IReadOnlyList<PermissionProjectDto>> GetMemberProjectsAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds);
    Task<IReadOnlyList<PermissionSelectionDto>> GetMemberSelectionAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds);
    Task SaveMemberPermissionsAsync(int actorId, int teamId, IReadOnlyCollection<int> memberIds, IReadOnlyCollection<int> projectIds, IReadOnlyDictionary<int, bool?> selections);
    Task<bool> IsAdministratorAsync(int staffId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Team>> GetTeamsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PermissionDefinitionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PermissionSelectionDto>> GetSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds, CancellationToken cancellationToken = default);
    Task SaveAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds, IReadOnlyDictionary<int, bool?> selections, CancellationToken cancellationToken = default);
    Task SaveConfigurationAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds,
        IReadOnlyDictionary<int, bool?> selections, IReadOnlyCollection<int>? projectIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<int>> GetProjectSelectionAsync(int roleId, int teamId, CancellationToken cancellationToken = default);
    Task<bool> HasProjectPermissionAsync(int staffId, string permissionKey, int projectId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<int>> GetAccessibleProjectIdsAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default);
    Task<bool> HasPermissionAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default);
    Task<bool> HasTeamPermissionAsync(int staffId, string permissionKey, int teamId);
}
