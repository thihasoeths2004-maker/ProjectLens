namespace ProjectLens.Domain.Entities;

public sealed class RoleTeamPermission
{
    public int Id { get; set; }
    public int RoleId { get; set; }
    public int TeamId { get; set; }
    public int PermissionId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public int? AssignedByStaffId { get; set; }
    public Role Role { get; set; } = null!;
    public Team Team { get; set; } = null!;
    public Permission Permission { get; set; } = null!;
    public Staff? AssignedByStaff { get; set; }
}
