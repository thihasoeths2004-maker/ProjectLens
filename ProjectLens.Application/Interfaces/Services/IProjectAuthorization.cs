namespace ProjectLens.Application.Interfaces.Services;

public interface IProjectAuthorization
{
    Task<bool> CanAsync(int projectId, string permissionKey);
    Task EnsureAsync(int projectId, string permissionKey);
    Task EnsureReadAsync(int projectId);
    Task<int> EnsureTeamManagementAsync(int teamId, int? expectedStaffId = null, bool requireTeamGrant = false,
        string permissionKey = "projects.edit");
    Task<IReadOnlyList<int>> GetAccessibleIdsAsync(string permissionKey, int? teamId = null);
}
