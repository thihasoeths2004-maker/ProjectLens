using System.Text;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Infrastructure.Security;

public static class BootstrapAdministrator
{
    public const string Command = "bootstrap-admin";
    public const string PasswordKey = "BootstrapAdmin:Password";
    public const string StaffId = "Admin001";
    public const int TemporaryPasswordMinimumLength = 6;

    public static bool IsValidTemporaryPassword(string? password) =>
        StaffPasswordRules.IsValid(password) &&
        password!.EnumerateRunes().Count() >= TemporaryPasswordMinimumLength;

    public static IQueryable<Staff> Account(ApplicationDbContext db) =>
        db.Staffs.Where(staff => staff.StaffId.ToUpper() == "ADMIN001");

    public static async Task<bool> ExistsAsync(IDbContextFactory<ApplicationDbContext> factory,
        CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await CountAccountsAsync(db, cancellationToken) == 1;
    }

    public static async Task<bool> CreateAsync(IDbContextFactory<ApplicationDbContext> factory, string password,
        TimeProvider clock, CancellationToken cancellationToken = default)
    {
        if (!IsValidTemporaryPassword(password))
            throw new ArgumentException("A valid temporary administrator password is required.", nameof(password));

        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        await strategyDb.Database.MigrateAsync(cancellationToken);
        var hash = StaffPasswordHasher.Hash(password);

        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // The lock belongs to this database transaction and serializes setup commands across hosts.
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = N'ProjectLens.BootstrapAdministrator',
                    @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;
                IF @result < 0
                    THROW 51003, 'Could not lock administrator setup. Run the command again.', 1;
                """, cancellationToken);

            var created = await CountAccountsAsync(db, cancellationToken) == 0;
            if (created)
            {
                db.Staffs.Add(new Staff
                {
                    Name = "Admin",
                    StaffId = StaffId,
                    JoinDate = clock.GetUtcNow().UtcDateTime.Date,
                    Password = hash,
                    MustChangePassword = true
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return created;
        });
    }

    private static async Task<int> CountAccountsAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var count = await Account(db).CountAsync(cancellationToken);
        if (count > 1)
            throw new InvalidOperationException($"Multiple accounts use the reserved staff ID {StaffId}. Resolve the conflict before continuing.");
        return count;
    }
}
