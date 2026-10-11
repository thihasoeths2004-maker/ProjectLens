using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Repositories;

public sealed class StaffRecoveryEmailRepository(IDbContextFactory<ApplicationDbContext> contextFactory,
    TimeProvider clock) : IStaffRecoveryEmailRepository
{
    public async Task<StaffRecoveryEmail?> GetAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().Where(x => x.Id == staffId)
            .Select(x => new StaffRecoveryEmail(x.Id, x.Name, x.CompanyEmail, x.RecoveryEmailVersion))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<StaffRecoveryEmailSaveResult> SaveAsync(int staffId, string? companyEmail, int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        var normalized = CompanyEmailRules.Normalize(companyEmail);
        var invalidatedAt = clock.GetUtcNow();
        var changeId = Guid.NewGuid();
        await using var strategyDb = await contextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyDb.Database.CreateExecutionStrategy();
        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                var staff = await db.Staffs.SingleOrDefaultAsync(x => x.Id == staffId, cancellationToken);
                if (staff is null) return StaffRecoveryEmailSaveResult.NotFound;
                if (staff.RecoveryEmailVersion != expectedVersion)
                {
                    // A SQL retry after a committed save must recognize only this operation's update.
                    if (staff.RecoveryEmailChangeId == changeId)
                        return StaffRecoveryEmailSaveResult.Saved;
                    return StaffRecoveryEmailSaveResult.Conflict;
                }
                if (string.Equals(staff.CompanyEmail, normalized, StringComparison.Ordinal))
                    return StaffRecoveryEmailSaveResult.Unchanged;
                if (normalized is not null && await db.Staffs.AnyAsync(x => x.Id != staffId &&
                    x.CompanyEmail == normalized, cancellationToken))
                    return StaffRecoveryEmailSaveResult.Duplicate;

                staff.CompanyEmail = normalized;
                staff.RecoveryEmailVersion = checked(expectedVersion + 1);
                staff.RecoveryEmailChangeId = changeId;
                await db.SaveChangesAsync(cancellationToken);
                await db.PasswordRecoverySessions.Where(x => x.StaffId == staffId &&
                        x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(x => x.InvalidatedAtUtc, invalidatedAt)
                        .SetProperty(x => x.OtpDigest, (string?)null)
                        .SetProperty(x => x.ResetTokenDigest, (string?)null), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return StaffRecoveryEmailSaveResult.Saved;
            });
        }
        catch (DbUpdateConcurrencyException) { return StaffRecoveryEmailSaveResult.Conflict; }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { return StaffRecoveryEmailSaveResult.Duplicate; }
    }
}
