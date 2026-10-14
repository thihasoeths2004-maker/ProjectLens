namespace ProjectLens.Shared.DTOs;

public class AuditLogResponseDto
{
    public long Id { get; set; }

    public string EntityName { get; set; } = string.Empty;

    public int? EntityId { get; set; }

    public int? ProjectId { get; set; }

    public string Action { get; set; } = string.Empty;

    public int? ChangedByStaffId { get; set; }

    public DateTime ChangedAt { get; set; }

    public string? ChangesJson { get; set; }

    public string? Source { get; set; }

    public string? ChangedByName { get; set; }

    public string? DisplayChangesJson { get; set; }

    public string? RelatedEntityName { get; set; }
}