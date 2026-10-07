using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace ProjectLens.Services;

public sealed class StaffProfilePasswordFeedback(IDataProtectionProvider protection)
{
    private readonly ITimeLimitedDataProtector protector = protection
        .CreateProtector("ProjectLens.Profile.PasswordChange.Success.v1").ToTimeLimitedDataProtector();

    public string CreateSuccessToken() => protector.Protect("password-changed", TimeSpan.FromMinutes(5));

    public bool IsSuccessToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        try { return protector.Unprotect(token) == "password-changed"; }
        catch (CryptographicException) { return false; }
    }
}
