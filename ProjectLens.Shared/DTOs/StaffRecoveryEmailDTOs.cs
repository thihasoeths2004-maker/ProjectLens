namespace ProjectLens.Shared.DTOs;

public sealed record StaffRecoveryEmail(int StaffId, string StaffName, string? CompanyEmail, int Version);

public enum StaffRecoveryEmailSaveResult
{
    Saved,
    Unchanged,
    NotFound,
    Duplicate,
    Conflict
}
