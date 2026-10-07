using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure.Security;

namespace ProjectLens.Infrastructure;

public static class StaffDataInitializer
{
    public static async Task InitializeAsync(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);

        var admin = await db.Staffs.AsNoTracking()
            .SingleOrDefaultAsync(staff => staff.Id == 1, cancellationToken);
        var birthday = new DateTime(2003, 4, 27);
        var joinDate = new DateTime(2026, 8, 9);

        if (admin is not null &&
            admin.Name == "Admin" &&
            admin.StaffId == "Admin001" &&
            !string.IsNullOrWhiteSpace(admin.Password) &&
            admin.NRC == "7/ThaKaNa(N)1234" &&
            admin.BtithDay == birthday &&
            admin.JoinDate == joinDate)
        {
            return;
        }

        var passwordHash = StaffPasswordHasher.Hash("admin");

        if (admin is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Staffs]
                SET [Name] = {"Admin"},
                    [StaffId] = {"Admin001"},
                    [Password] = CASE WHEN [Password] IS NULL OR LTRIM(RTRIM([Password])) = N'' THEN {passwordHash} ELSE [Password] END,
                    [NRC] = {"7/ThaKaNa(N)1234"},
                    [BtithDay] = {birthday},
                    [JoinDate] = {joinDate}
                WHERE [Id] = 1
                """, cancellationToken);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [Staffs] ON", cancellationToken);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [Staffs] ([Id], [Name], [StaffId], [Password], [NRC], [BtithDay], [JoinDate], [PhotoUrl])
                VALUES (1, {"Admin"}, {"Admin001"}, {passwordHash}, {"7/ThaKaNa(N)1234"}, {birthday}, {joinDate}, NULL)
                """, cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [Staffs] OFF", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
