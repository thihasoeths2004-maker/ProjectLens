namespace ProjectLens.Domain.Entities;

public sealed class Permission
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Module { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public ICollection<RoleTeamPermission> RoleTeamPermissions { get; set; } = new List<RoleTeamPermission>();
}
