using Microsoft.Extensions.Options;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Services.PasswordRecovery;

public enum RecoveryStatus { Requested, Verified, Reset, InvalidEmail, EmailNotRegistered, InvalidCode, InvalidSession, InvalidPassword, ConfirmationMismatch, Unavailable }
public sealed record RecoveryResult(RecoveryStatus Status, string? FlowToken = null, string? GrantToken = null,
    DateTimeOffset? ExpiresAtUtc = null);
public sealed record RecoveryPageState(string Code, DateTimeOffset? ExpiresAtUtc = null);

public sealed class PasswordRecoveryService(PasswordRecoveryStore store, PasswordRecoverySecrets secrets,
    PasswordRecoveryDispatch dispatch, IOptions<PasswordRecoveryOptions> options, TimeProvider clock)
{
    public async Task<RecoveryPageState> GetPageStateAsync(string? flowToken, string? grantToken,
        CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled) return new("unavailable");
        if (string.IsNullOrEmpty(flowToken)) return new("email");
        var flow = secrets.ReadFlow(flowToken);
        if (flow is null) return new("expired");
        if (string.IsNullOrEmpty(grantToken)) return new("verify", flow.ExpiresAtUtc);
        var grant = secrets.ReadGrant(grantToken);
        if (grant is null || grant.SessionId != flow.Id ||
            !await store.IsGrantCurrentAsync(flow.Id, secrets.GrantDigest(flow.Id, grant.Token), cancellationToken))
            return new("expired");
        return new("reset", grant.ExpiresAtUtc);
    }

    public async Task<RecoveryResult> StartAsync(string email, CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled) return new(RecoveryStatus.Unavailable);
        string? address;
        try { address = CompanyEmailRules.Normalize(email); }
        catch (ArgumentException) { return new(RecoveryStatus.InvalidEmail); }
        if (address is null) return new(RecoveryStatus.InvalidEmail);
        if (!await store.IsEmailRegisteredAsync(address, cancellationToken))
            return new(RecoveryStatus.EmailNotRegistered);
        var flow = new RecoveryFlow(Guid.NewGuid(), address, clock.GetUtcNow() + PasswordRecoveryPolicy.SessionLifetime);
        await IssueAsync(flow, cancellationToken);
        // Registration is explicit; this response does not confirm SMTP delivery or bypass sending limits.
        return new(RecoveryStatus.Requested, FlowToken: secrets.ProtectFlow(flow), ExpiresAtUtc: flow.ExpiresAtUtc);
    }

    public async Task<RecoveryResult> ResendAsync(string? flowToken, CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled) return new(RecoveryStatus.Unavailable);
        var flow = secrets.ReadFlow(flowToken);
        if (flow is null) return new(RecoveryStatus.InvalidSession);
        if (!await store.IsEmailRegisteredAsync(flow.Email, cancellationToken))
            return new(RecoveryStatus.EmailNotRegistered);
        await IssueAsync(flow, cancellationToken);
        return new(RecoveryStatus.Requested, ExpiresAtUtc: flow.ExpiresAtUtc);
    }

    private async Task IssueAsync(RecoveryFlow flow, CancellationToken cancellationToken)
    {
        var otp = PasswordRecoverySecrets.NewOtp();
        var emailDigest = secrets.EmailDigest(flow.Email);
        var otpDigest = secrets.OtpDigest(flow.Id, otp);
        var delivery = await store.ReserveAsync(flow, emailDigest, Guid.NewGuid(), cancellationToken);
        if (delivery is null) return;
        dispatch.TryEnqueue(new RecoveryMail(delivery.Email, "ProjectLens password recovery code",
            $"Your ProjectLens password recovery code is: {otp}\n\n" +
            "It expires within 5 minutes. Use only the most recent code. Never share this code.\n" +
            "If you did not request a password reset, you can ignore this email. Your password has not changed.",
            delivery, emailDigest, otpDigest));
    }

    public async Task<RecoveryResult> VerifyAsync(string? flowToken, string? otp, CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled) return new(RecoveryStatus.Unavailable);
        var flow = secrets.ReadFlow(flowToken);
        if (flow is null) return new(RecoveryStatus.InvalidSession);
        var candidate = otp is { Length: 6 } && otp.All(c => c is >= '0' and <= '9') ? otp : "invalid-code";
        var token = PasswordRecoverySecrets.NewGrantToken();
        var verified = await store.VerifyAsync(flow, secrets.EmailDigest(flow.Email), secrets.OtpDigest(flow.Id, candidate),
            secrets.GrantDigest(flow.Id, token), cancellationToken);
        if (!verified.Verified) return new(RecoveryStatus.InvalidCode);
        var grant = new RecoveryGrant(flow.Id, token, verified.ExpiresAtUtc!.Value);
        return new(RecoveryStatus.Verified, GrantToken: secrets.ProtectGrant(grant), ExpiresAtUtc: grant.ExpiresAtUtc);
    }

    public async Task<RecoveryResult> ResetAsync(string? flowToken, string? grantToken, string? password, string? confirmation,
        CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled) return new(RecoveryStatus.Unavailable);
        var flow = secrets.ReadFlow(flowToken);
        var grant = secrets.ReadGrant(grantToken);
        if (flow is null || grant is null || grant.SessionId != flow.Id) return new(RecoveryStatus.InvalidSession);
        if (!StaffPasswordRules.IsValid(password)) return new(RecoveryStatus.InvalidPassword);
        if (!string.Equals(password, confirmation, StringComparison.Ordinal)) return new(RecoveryStatus.ConfirmationMismatch);
        var result = await store.ResetAsync(flow, secrets.EmailDigest(flow.Email), secrets.GrantDigest(flow.Id, grant.Token),
            StaffPasswordHasher.Hash(password!), cancellationToken);
        if (!result.Success) return new(RecoveryStatus.InvalidSession);
        dispatch.TryEnqueue(new RecoveryMail(result.Email!, "Your ProjectLens password was reset",
            "Your ProjectLens password was reset through company email recovery. Existing sign-ins have been revoked.\n\n" +
            "If you did not make this change, contact your company administrator immediately."));
        return new(RecoveryStatus.Reset);
    }
}
