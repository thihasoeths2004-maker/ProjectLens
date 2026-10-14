namespace ProjectLens.Domain.Entities;

// A keyed email digest allows equal abuse controls for registered and unknown addresses.
// Keep this separate from sessions so restarting a flow cannot reset account-wide limits.
public sealed class PasswordRecoveryRateLimit
{
    public string EmailDigest { get; set; } = string.Empty;
    public DateTimeOffset WindowStartedAtUtc { get; set; }
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LastSentAtUtc { get; set; }
    public Guid? LastSendOperationId { get; set; }
    public Guid? LastFailedAttemptId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
