using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure.Security;

namespace ProjectLens.Infrastructure;

public static class StaffDataInitializer
{
    private static readonly (string Key, string Name, string Module, string Description, int SortOrder)[] PermissionCatalog =
    [
        ("projects.view", "View projects", "Projects", "Open project lists and details.", 10),
        ("projects.manage", "Manage projects", "Projects", "Create, edit, and archive projects.", 20),
        ("tasks.view", "View tasks", "Tasks", "Open the task workspace.", 10),
        ("tasks.progress.view", "View project progress", "Tasks", "View project progress summaries, phase progress, and matching-task lists.", 15),
        ("tasks.create", "Create tasks", "Tasks", "Create new tasks.", 20),
        ("tasks.edit", "Edit tasks", "Tasks", "Edit task rows and phase data.", 30),
        ("tasks.delete", "Delete tasks", "Tasks", "Remove tasks and task details.", 40),
        ("tasks.export", "Export tasks", "Tasks", "Export task data.", 50),
        // External Review actions are separate grants; report generation is deferred.
        ("externalreviews.view", "View external reviews", "External Review", "View assigned-project findings and weekly/monthly summaries.", 10),
        ("externalreviews.add", "Add external reviews", "External Review", "Add numbered external review findings.", 20),
        ("externalreviews.edit", "Edit external reviews", "External Review", "Edit external review findings.", 30),
        ("externalreviews.delete", "Delete external reviews", "External Review", "Delete individual external review findings.", 40),
        ("staff.view", "View staff", "Staff", "Open the staff directory.", 10),
        ("staff.manage", "Manage staff", "Staff", "Register, edit, and remove staff.", 20),
        ("holidays.manage", "Manage holidays", "Configuration", "Maintain the working calendar.", 10),
        ("permissions.manage", "Manage permissions", "Configuration", "Assign permissions by role and team.", 20),
        // Setup remains delegable through Role Permission; shared category maintenance is administrator-only.
        ("externalreviews.setup", "Manage External Review setup", "Configuration", "Manage assigned-project phase mappings. Review categories are administrator-only. Requires View external reviews.", 30)
    ];

    public static async Task InitializeAsync(IDbContextFactory<ApplicationDbContext> contextFactory, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
        await EnsureAdministratorAsync(db, cancellationToken);
        await EnsurePermissionCatalogAsync(db, cancellationToken);
    }

    private static async Task EnsureAdministratorAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var admin = await db.Staffs.SingleOrDefaultAsync(staff => staff.Id == 1, cancellationToken);
        var birthday = new DateTime(2003, 4, 27);
        var joinDate = new DateTime(2026, 8, 9);
        var passwordHash = StaffPasswordHasher.Hash("admin");
        if (admin is null)
        {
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
            catch { await transaction.RollbackAsync(cancellationToken); throw; }
            return;
        }
        if (admin.Name != "Admin" || admin.StaffId != "Admin001" || string.IsNullOrWhiteSpace(admin.Password) || admin.NRC != "7/ThaKaNa(N)1234" || admin.BtithDay != birthday || admin.JoinDate != joinDate)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Staffs] SET [Name] = {"Admin"}, [StaffId] = {"Admin001"},
                    [Password] = CASE WHEN [Password] IS NULL OR LTRIM(RTRIM([Password])) = N'' THEN {passwordHash} ELSE [Password] END,
                    [NRC] = {"7/ThaKaNa(N)1234"}, [BtithDay] = {birthday}, [JoinDate] = {joinDate} WHERE [Id] = 1
                """, cancellationToken);
        }
    }

    private static async Task EnsurePermissionCatalogAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var existing = await db.Permissions.ToDictionaryAsync(x => x.Key, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var item in PermissionCatalog)
        {
            if (!existing.ContainsKey(item.Key)) db.Permissions.Add(new Permission { Key = item.Key, Name = item.Name, Module = item.Module, Description = item.Description, SortOrder = item.SortOrder });
            // Correct the narrowed setup description without changing any role/team assignments.
            else if (item.Key == "externalreviews.setup") existing[item.Key].Description = item.Description;
        }
        await db.SaveChangesAsync(cancellationToken);
        // Permission assignments are administrator-managed data. Startup may add missing catalog definitions, but must never grant or restore role/team assignments.
    }
}
