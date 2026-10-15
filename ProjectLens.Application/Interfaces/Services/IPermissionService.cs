using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Services;

public sealed record PermissionDefinitionDto(int Id, string Key, string Name, string Module, string Description, int SortOrder);
public sealed record PermissionSelectionDto(int PermissionId, bool? IsSelected);

public interface IPermissionService
{
    Task<bool> IsAdministratorAsync(int staffId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Team>> GetTeamsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PermissionDefinitionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PermissionSelectionDto>> GetSelectionAsync(int roleId, IReadOnlyCollection<int> teamIds, CancellationToken cancellationToken = default);
    Task SaveAsync(int actorStaffId, int roleId, IReadOnlyCollection<int> teamIds, IReadOnlyDictionary<int, bool?> selections, CancellationToken cancellationToken = default);
    Task<bool> HasPermissionAsync(int staffId, string permissionKey, int? targetTeamId = null, CancellationToken cancellationToken = default);
}
