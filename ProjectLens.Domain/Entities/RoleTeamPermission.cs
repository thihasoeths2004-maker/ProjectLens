namespace ProjectLens.Domain.Entities;

public sealed class RoleTeamPermission
{
    public int Id { get; set; }
    public int RoleId { get; set; }
    public int TeamId { get; set; }
    public int PermissionId { get; set; }
    // Null identifies team scope; a value identifies an exact project scope.
    public int? ProjectId { get; set; }
    // Null retains role grants. A value identifies the explicitly configured recipient.
    public int? StaffId { get; set; }
    // Historical grants remain independent; only new delegations follow the manager ceiling.
    public bool IsDelegated { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public int? AssignedByStaffId { get; set; }
    public Role Role { get; set; } = null!;
    public Team Team { get; set; } = null!;
    public Permission Permission { get; set; } = null!;
    public Project? Project { get; set; }
    public Staff? Staff { get; set; }
    public Staff? AssignedByStaff { get; set; }
}
