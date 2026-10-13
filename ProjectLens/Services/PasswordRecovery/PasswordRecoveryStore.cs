using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services.PasswordRecovery;

public sealed record RecoveryDelivery(Guid SessionId, Guid IssueId, string Email, DateTimeOffset ExpiresAtUtc);
public sealed record RecoveryVerification(bool Verified, DateTimeOffset? ExpiresAtUtc = null);
public sealed record RecoveryReset(bool Success, string? Email = null);

// SQL owns deadlines and single-use state. An email-scoped transaction lock serializes
// all flows for one address, including addresses that aren't assigned to an employee.
public sealed class PasswordRecoveryStore(IDbContextFactory<ApplicationDbContext> factory, TimeProvider clock)
{
    public async Task<bool> IsEmailRegisteredAsync(string email, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().AnyAsync(staff => staff.CompanyEmail == email, cancellationToken);
    }

    public Task<RecoveryDelivery?> ReserveAsync(RecoveryFlow flow, string emailDigest, Guid issueId,
        CancellationToken cancellationToken) => InTransactionAsync<RecoveryDelivery?>(emailDigest, async db =>
    {
        var now = clock.GetUtcNow();
        if (flow.ExpiresAtUtc <= now) return null;
        var limit = await GetLimitAsync(db, emailDigest, now, cancellationToken);
        var session = await db.PasswordRecoverySessions.Include(x => x.Staff)
            .SingleOrDefaultAsync(x => x.Id == flow.Id, cancellationToken);
        // Retry receipt: do not reserve a second send after an ambiguous SQL commit.
        if (limit.LastSendOperationId == issueId)
            return session?.OtpIssueId == issueId ? Delivery(session) : null;
        if (limit.SendCount >= PasswordRecoveryPolicy.MaximumSends ||
            limit.FailedAttempts >= PasswordRecoveryPolicy.MaximumFailedAttempts ||
            limit.LastSentAtUtc is { } last && now < last + PasswordRecoveryPolicy.ResendCooldown)
            return null;
        if (session is not null && (!Current(session, now) || session.VerifiedAtUtc is not null ||
            session.FailedAttempts >= PasswordRecoveryPolicy.MaximumFailedAttempts)) return null;

        limit.SendCount++;
        limit.LastSentAtUtc = now;
        limit.LastSendOperationId = issueId;
        var staff = session?.Staff ?? await db.Staffs.SingleOrDefaultAsync(x => x.CompanyEmail == flow.Email, cancellationToken);
        if (staff is not null)
        {
            if (session is null)
            {
                // A newly permitted flow supersedes older sessions for the same account.
                await db.PasswordRecoverySessions.Where(x => x.StaffId == staff.Id &&
                        x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.InvalidatedAtUtc, now)
                        .SetProperty(x => x.OtpDigest, (string?)null)
                        .SetProperty(x => x.ResetTokenDigest, (string?)null), cancellationToken);
                session = new PasswordRecoverySession
                {
                    Id = flow.Id, StaffId = staff.Id, Staff = staff, CompanyEmail = flow.Email,
                    RecoveryEmailVersion = staff.RecoveryEmailVersion, AuthenticationVersion = staff.AuthenticationVersion,
                    CreatedAtUtc = flow.ExpiresAtUtc - PasswordRecoveryPolicy.SessionLifetime,
                    SessionExpiresAtUtc = flow.ExpiresAtUtc
                };
                db.PasswordRecoverySessions.Add(session);
            }
            session.SendCount++;
            session.LastSentAtUtc = now;
            session.OtpIssueId = issueId;
            session.OtpExpiresAtUtc = Earlier(now + PasswordRecoveryPolicy.OtpLifetime, flow.ExpiresAtUtc);
            // Activate the digest only when Graph accepts this particular message.
            // A resend immediately invalidates the previous OTP.
            session.OtpDigest = null;
        }
        await db.SaveChangesAsync(cancellationToken);
        return session is null ? null : Delivery(session);
    }, cancellationToken);

    public async Task<bool> CanDeliverAsync(RecoveryDelivery delivery, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var session = await db.PasswordRecoverySessions.Include(x => x.Staff).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == delivery.SessionId, cancellationToken);
        var now = clock.GetUtcNow();
        return session is not null && Current(session, now) && session.VerifiedAtUtc is null &&
            session.OtpIssueId == delivery.IssueId && session.OtpExpiresAtUtc > now;
    }

    public async Task<bool> IsGrantCurrentAsync(Guid sessionId, string grantDigest, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var session = await db.PasswordRecoverySessions.Include(x => x.Staff).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        var now = clock.GetUtcNow();
        return session is not null && Current(session, now) && session.VerifiedAtUtc is not null &&
            session.ResetExpiresAtUtc > now && PasswordRecoverySecrets.Matches(session.ResetTokenDigest, grantDigest);
    }

    public Task CompleteDeliveryAsync(RecoveryDelivery delivery, string emailDigest, string otpDigest,
        CancellationToken cancellationToken) => InTransactionAsync(emailDigest, async db =>
    {
        var now = clock.GetUtcNow();
        var session = await db.PasswordRecoverySessions.Include(x => x.Staff)
            .SingleOrDefaultAsync(x => x.Id == delivery.SessionId, cancellationToken);
        if (session is not null && Current(session, now) && session.OtpIssueId == delivery.IssueId &&
            session.VerifiedAtUtc is null && session.OtpExpiresAtUtc > now)
        {
            session.OtpDigest = otpDigest;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }, cancellationToken);

    public Task<RecoveryVerification> VerifyAsync(RecoveryFlow flow, string emailDigest, string otpDigest,
        string grantDigest, CancellationToken cancellationToken)
    {
        var attemptId = Guid.NewGuid();
        return InTransactionAsync(emailDigest, async db =>
        {
            var now = clock.GetUtcNow();
            if (flow.ExpiresAtUtc <= now) return new RecoveryVerification(false);
            var limit = await GetLimitAsync(db, emailDigest, now, cancellationToken);
            var session = await db.PasswordRecoverySessions.Include(x => x.Staff)
                .SingleOrDefaultAsync(x => x.Id == flow.Id, cancellationToken);
            if (session is not null && Current(session, now) && session.VerifiedAtUtc is not null &&
                PasswordRecoverySecrets.Matches(session.ResetTokenDigest, grantDigest) && session.ResetExpiresAtUtc > now)
                return new RecoveryVerification(true, session.ResetExpiresAtUtc); // This invocation's commit retry only.
            if (limit.LastFailedAttemptId == attemptId || limit.FailedAttempts >= PasswordRecoveryPolicy.MaximumFailedAttempts)
                return new RecoveryVerification(false);
            if (session is not null && Current(session, now) && session.VerifiedAtUtc is null &&
                session.FailedAttempts < PasswordRecoveryPolicy.MaximumFailedAttempts &&
                session.OtpExpiresAtUtc > now && PasswordRecoverySecrets.Matches(session.OtpDigest, otpDigest))
            {
                session.VerifiedAtUtc = now;
                session.OtpDigest = null;
                session.ResetTokenDigest = grantDigest;
                session.ResetExpiresAtUtc = Earlier(now + PasswordRecoveryPolicy.ResetLifetime, session.SessionExpiresAtUtc);
                await db.SaveChangesAsync(cancellationToken);
                return new RecoveryVerification(true, session.ResetExpiresAtUtc);
            }
            limit.FailedAttempts++;
            limit.LastFailedAttemptId = attemptId;
            if (session is not null && Current(session, now) && session.VerifiedAtUtc is null)
            {
                session.FailedAttempts++;
                if (session.FailedAttempts >= PasswordRecoveryPolicy.MaximumFailedAttempts ||
                    limit.FailedAttempts >= PasswordRecoveryPolicy.MaximumFailedAttempts)
                {
                    session.InvalidatedAtUtc = now;
                    session.OtpDigest = null;
                    session.ResetTokenDigest = null;
                }
            }
            await db.SaveChangesAsync(cancellationToken);
            return new RecoveryVerification(false);
        }, cancellationToken);
    }

    public Task<RecoveryReset> ResetAsync(RecoveryFlow flow, string emailDigest, string grantDigest,
        string newHash, CancellationToken cancellationToken) => InTransactionAsync(emailDigest, async db =>
    {
        var now = clock.GetUtcNow();
        var session = await db.PasswordRecoverySessions.Include(x => x.Staff)
            .SingleOrDefaultAsync(x => x.Id == flow.Id, cancellationToken);
        // The random salted hash is this reset operation's receipt after an ambiguous commit.
        if (session?.ConsumedAtUtc is not null && string.Equals(session.Staff.Password, newHash, StringComparison.Ordinal))
            return new RecoveryReset(true, session.CompanyEmail);
        if (session is null || !Current(session, now) || session.VerifiedAtUtc is null ||
            session.ResetExpiresAtUtc is null || session.ResetExpiresAtUtc <= now ||
            !PasswordRecoverySecrets.Matches(session.ResetTokenDigest, grantDigest)) return new RecoveryReset(false);

        session.Staff.Password = newHash;
        session.Staff.AuthenticationVersion = checked(session.Staff.AuthenticationVersion + 1);
        session.ConsumedAtUtc = now;
        session.OtpDigest = null;
        session.ResetTokenDigest = null;
        await db.SaveChangesAsync(cancellationToken);
        await db.PasswordRecoverySessions.Where(x => x.StaffId == session.StaffId && x.Id != session.Id &&
                x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.InvalidatedAtUtc, now)
                .SetProperty(x => x.OtpDigest, (string?)null).SetProperty(x => x.ResetTokenDigest, (string?)null), cancellationToken);
        return new RecoveryReset(true, session.CompanyEmail);
    }, cancellationToken);

    private async Task<T> InTransactionAsync<T>(string emailDigest, Func<ApplicationDbContext, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyDb.Database.CreateExecutionStrategy();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await strategy.ExecuteAsync(async () =>
                {
                    await using var db = await factory.CreateDbContextAsync(cancellationToken);
                    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                    var resource = "ProjectLens.Recovery:" + emailDigest;
                    await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51000, 'Recovery operation busy', 1;", cancellationToken);
                    var result = await operation(db);
                    await transaction.CommitAsync(cancellationToken);
                    return result;
                });
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2) { /* Recheck current staff/session versions. */ }
        }
    }

    private static async Task<PasswordRecoveryRateLimit> GetLimitAsync(ApplicationDbContext db, string emailDigest,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limit = await db.PasswordRecoveryRateLimits.SingleOrDefaultAsync(x => x.EmailDigest == emailDigest, cancellationToken);
        if (limit is null)
        {
            limit = new PasswordRecoveryRateLimit { EmailDigest = emailDigest, WindowStartedAtUtc = now };
            db.PasswordRecoveryRateLimits.Add(limit);
        }
        else if (now >= limit.WindowStartedAtUtc + PasswordRecoveryPolicy.RateWindow)
        {
            limit.WindowStartedAtUtc = now;
            limit.SendCount = 0;
            limit.FailedAttempts = 0;
            limit.LastSendOperationId = null;
            limit.LastFailedAttemptId = null;
        }
        return limit;
    }

    private static bool Current(PasswordRecoverySession session, DateTimeOffset now) =>
        session.InvalidatedAtUtc is null && session.ConsumedAtUtc is null && session.SessionExpiresAtUtc > now &&
        session.RecoveryEmailVersion == session.Staff.RecoveryEmailVersion &&
        session.AuthenticationVersion == session.Staff.AuthenticationVersion &&
        string.Equals(session.CompanyEmail, session.Staff.CompanyEmail, StringComparison.Ordinal);

    private static RecoveryDelivery Delivery(PasswordRecoverySession session) =>
        new(session.Id, session.OtpIssueId!.Value, session.CompanyEmail, session.OtpExpiresAtUtc);
    private static DateTimeOffset Earlier(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;
}
