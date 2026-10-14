using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace ProjectLens.Services.PasswordRecovery;

public sealed record RecoveryFlow(Guid Id, string Email, DateTimeOffset ExpiresAtUtc);
public sealed record RecoveryGrant(Guid SessionId, string Token, DateTimeOffset ExpiresAtUtc);

public sealed class PasswordRecoverySecrets(IDataProtectionProvider protection,
    IOptions<PasswordRecoveryOptions> options, TimeProvider clock)
{
    private readonly IDataProtector flowProtector = protection.CreateProtector("ProjectLens.Recovery.Flow.v1");
    private readonly IDataProtector grantProtector = protection.CreateProtector("ProjectLens.Recovery.Grant.v1");

    public static string NewOtp() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    public static string NewGrantToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string EmailDigest(string email) => Digest("email", email);
    public string OtpDigest(Guid sessionId, string otp) => Digest("otp", $"{sessionId:N}:{otp}");
    public string GrantDigest(Guid sessionId, string token) => Digest("grant", $"{sessionId:N}:{token}");

    private string Digest(string purpose, string value)
    {
        var key = Convert.FromBase64String(options.Value.DigestKey ?? "");
        try { return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{purpose}:{value}"))); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static bool Matches(string? stored, string actual) => stored is { Length: 64 } && actual.Length == 64 &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored), Encoding.ASCII.GetBytes(actual));

    public string ProtectFlow(RecoveryFlow flow) => flowProtector.Protect(JsonSerializer.Serialize(flow));
    public string ProtectGrant(RecoveryGrant grant) => grantProtector.Protect(JsonSerializer.Serialize(grant));

    public RecoveryFlow? ReadFlow(string? token)
    {
        var flow = Read<RecoveryFlow>(flowProtector, token);
        if (flow is null || flow.Id == Guid.Empty || flow.ExpiresAtUtc <= clock.GetUtcNow()) return null;
        return flow;
    }

    public RecoveryGrant? ReadGrant(string? token)
    {
        var grant = Read<RecoveryGrant>(grantProtector, token);
        return grant is not null && grant.Token is { Length: 64 } && grant.ExpiresAtUtc > clock.GetUtcNow() ? grant : null;
    }

    private static T? Read<T>(IDataProtector protector, string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096) return default;
        try { return JsonSerializer.Deserialize<T>(protector.Unprotect(token)); }
        catch (CryptographicException) { return default; }
        catch (JsonException) { return default; }
    }
}
