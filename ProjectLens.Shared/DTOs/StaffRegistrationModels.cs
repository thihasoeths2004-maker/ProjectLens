namespace ProjectLens.Application.Models;

public sealed record StaffRegistrationRequest(string Name, string EmployeeId, string Nrc, string? CompanyEmail,
    DateTime? DateOfBirth, DateTime? JoinDate, int TeamId, int RoleId);

public sealed record RegistrationValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static RegistrationValidationResult Success { get; } = new(true, []);
}

public sealed record StaffRegistrationResult(bool Created, bool Duplicate, string? Error = null);

public sealed class StaffImportResult
{
    public int Created { get; init; }
    public int Updated { get; init; }
    public int Skipped { get; init; }
    public int Invalid { get; init; }
}

public sealed record ExistingStaffRegistration(int Id, string Name, string EmployeeId, string Nrc,
    string? CompanyEmail, DateTime DateOfBirth, DateTime JoinDate, int TeamId, int RoleId, bool IsInactive);

public enum StaffMembershipStatus { Unassigned, Active, Inactive }

public sealed record StaffDirectoryItem(int Id, string Name, string EmployeeId, string Nrc,
    string? CompanyEmail, DateTime DateOfBirth, DateTime JoinDate, int DepartmentId, string DepartmentName, int? TeamId, string TeamName,
    int? RoleId, string Position, string? PhotoUrl, StaffMembershipStatus Status);

public sealed record StaffReactivationRequest(int TeamId, int RoleId);

public sealed record StaffUpdateRequest(string Name, string EmployeeId, string Nrc,
    string? CompanyEmail, DateTime? DateOfBirth, DateTime? JoinDate, int TeamId, int RoleId,
    string? PhotoUrl, bool PreserveMembership = false);

public sealed record StaffUpdateResult(bool Saved, bool Duplicate, StaffDirectoryItem? Staff = null,
    string? Error = null);

public sealed record StaffManagementScope(string EmployeeId, bool IsAdministrator,
    IReadOnlyList<int> TeamIds, int? PrimaryTeamId, int? PrimaryRoleId, StaffMembershipStatus Status);
