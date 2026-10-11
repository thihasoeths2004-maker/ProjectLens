namespace ProjectLens.Application.Interfaces.Services;

public sealed record TaskPermissionSet(bool View, bool Create, bool Edit, bool Delete, bool Export)
{
    public static TaskPermissionSet None { get; } = new(false, false, false, false, false);
}

public interface ITaskAuthorization
{
    Task<TaskPermissionSet> GetPermissionsAsync(int projectId);
    Task EnsurePermissionAsync(int projectId, string permissionKey);
}
