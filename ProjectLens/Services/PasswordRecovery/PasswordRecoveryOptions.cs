namespace ProjectLens.Services.PasswordRecovery;

public sealed class PasswordRecoveryOptions
{
    public const string SectionName = "PasswordRecovery";
    public bool Enabled { get; set; }
    // A stable server-only HMAC key; provision from the host's secret store.
    public string? DigestKey { get; set; }

    public bool IsValid()
    {
        if (!Enabled) return true;
        try { return Convert.FromBase64String(DigestKey ?? "").Length == 32; }
        catch (FormatException) { return false; }
    }
}

public static class PasswordRecoveryPolicy
{
    public static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public const int MaximumSends = 3;
    public const int MaximumFailedAttempts = 5;
}
