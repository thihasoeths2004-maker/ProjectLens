namespace ProjectLens.Domain.Entities;

public sealed class PasswordRecoverySession
{
    public Guid Id { get; set; }
    public int StaffId { get; set; }
    public Staff Staff { get; set; } = null!;
    public string CompanyEmail { get; set; } = string.Empty;
    public int RecoveryEmailVersion { get; set; }
    public int AuthenticationVersion { get; set; }
    public string? OtpDigest { get; set; }
    public Guid? OtpIssueId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset OtpExpiresAtUtc { get; set; }
    public DateTimeOffset SessionExpiresAtUtc { get; set; }
    public DateTimeOffset? LastSentAtUtc { get; set; }
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public string? ResetTokenDigest { get; set; }
    public DateTimeOffset? ResetExpiresAtUtc { get; set; }
    public DateTimeOffset? ConsumedAtUtc { get; set; }
    public DateTimeOffset? InvalidatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
