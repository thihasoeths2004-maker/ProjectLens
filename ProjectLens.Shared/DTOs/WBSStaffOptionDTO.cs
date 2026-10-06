namespace ProjectLens.Shared.DTOs;

public class WBSStaffOptionDTO
{
    public int Id { get; set; }
    public string StaffId { get; set; } = string.Empty;
    public bool HasAdministratorRole { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
}
