using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure.Security;

namespace ProjectLens.Infrastructure;

public static class StaffDataInitializer
{
    private static readonly (string Key, string Name, string Module, string Description, int SortOrder)[] PermissionCatalog =
    [
        ("projects.view", "View projects", "Projects", "Open project lists and details.", 10),
        ("projects.create", "New Project", "Projects", "Create a new project manually or import a project and its tasks from Excel in the current team.", 20),
        ("projects.edit", "Edit", "Projects", "Edit project details, members, phases, and settings. Requires View projects.", 40),
        ("projects.archive", "Archive", "Projects", "Archive or restore projects; permanently delete eligible archived projects. Requires View projects.", 50),
        (ProjectDetailPermissions.Phases, "Phases", "Projects", "Open the Phases tab in Project Details. Changes also require Edit. Requires View projects.", 60),
        (ProjectDetailPermissions.History, "History", "Projects", "Read project history in Project Details. Requires View projects.", 80),
        ("tasks.view", "View tasks", "Tasks", "Open the task workspace.", 10),
        ("tasks.progress.view", "View project progress", "Tasks", "View project progress summaries, phase progress, and matching-task lists.", 15),
        ("tasks.create", "Create tasks", "Tasks", "Create new tasks and open the Tasks tab in Project Details.", 20),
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
        ("externalreviews.setup", "Manage External Review setup", "Configuration", "Manage assigned-project phase mappings. Review categories are administrator-only. Requires View external reviews.", 30),
        ("organization.departments.manage", "Manage departments", "Organization configuration", "Create, edit, and delete departments.", 10),
        ("organization.teams.manage", "Manage teams", "Organization configuration", "Create, edit, and delete teams; select their departments.", 20),
        ("organization.roles.manage", "Manage roles", "Organization configuration", "Create, edit, and delete custom roles.", 30),
        ("organization.phases.manage", "Manage phases", "Organization configuration", "Create, edit, and delete phase definitions.", 40),
        (PermissionScope.ProjectAccess, "Project access", "Internal", "Role access to a specific team project.", 0)
    ];

    public static async Task InitializeAsync(IDbContextFactory<ApplicationDbContext> contextFactory, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
        await EnsureTeamDepartmentSchemaAsync(db, cancellationToken);
        await EnsureSystemRolesAsync(db, cancellationToken);
        await EnsureAdministratorAsync(db, cancellationToken);
        await EnsurePermissionCatalogAsync(db, cancellationToken);
    }

    private static async Task EnsureSystemRolesAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            foreach (var name in new[] { PermissionScope.AdministratorRole, PermissionScope.ProjectManagerRole })
            {
                var normalized = name.ToUpperInvariant();
                var role = await db.Roles.SingleOrDefaultAsync(r => EF.Property<string>(r, "NormalizedName") == normalized, cancellationToken);
                if (role is null) db.Roles.Add(new Role { Name = name });
                else role.Name = name; // Keep the existing ID, memberships and grants.
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        // Role definitions are system data. Never create memberships or permission grants here.
    }

    private static async Task EnsureTeamDepartmentSchemaAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        // This repository intentionally keeps EF migration files local. Upgrade the
        // legacy duplicated TeamMember.DepartmentId shape in an idempotent transaction
        // before EF queries the new relationship.
        const string addTeamDepartmentColumnSql = """
            IF COL_LENGTH(N'dbo.Teams', N'DepartmentId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Teams] ADD [DepartmentId] int NULL;
            END;
            """;

        const string migrateLegacyDepartmentSql = """
            IF EXISTS
            (
                SELECT 1
                FROM [dbo].[TeamMembers] AS member
                GROUP BY member.[TeamId]
                HAVING COUNT(DISTINCT member.[DepartmentId]) > 1
            )
                THROW 51000, 'A team has memberships assigned to more than one department. Resolve the assignments before upgrading.', 1;

            UPDATE team
            SET [DepartmentId] = source.[DepartmentId]
            FROM [dbo].[Teams] AS team
            CROSS APPLY
            (
                SELECT TOP (1) member.[DepartmentId]
                FROM [dbo].[TeamMembers] AS member
                WHERE member.[TeamId] = team.[Id]
                ORDER BY member.[IsCurrent] DESC, member.[AssignedDate] DESC, member.[Id] DESC
            ) AS source
            WHERE team.[DepartmentId] IS NULL;

            IF EXISTS
            (
                SELECT 1
                FROM [dbo].[TeamMembers] AS member
                INNER JOIN [dbo].[Teams] AS team ON team.[Id] = member.[TeamId]
                WHERE member.[DepartmentId] <> team.[DepartmentId]
            )
                THROW 51001, 'A TeamMember department does not match its Team department. Resolve the assignments before upgrading.', 1;

            DECLARE @departmentForeignKey sysname;
            SELECT TOP (1) @departmentForeignKey = foreignKey.[name]
            FROM sys.foreign_keys AS foreignKey
            INNER JOIN sys.foreign_key_columns AS foreignKeyColumn
                ON foreignKeyColumn.[constraint_object_id] = foreignKey.[object_id]
            INNER JOIN sys.columns AS columnInfo
                ON columnInfo.[object_id] = foreignKeyColumn.[parent_object_id]
               AND columnInfo.[column_id] = foreignKeyColumn.[parent_column_id]
            WHERE foreignKeyColumn.[parent_object_id] = OBJECT_ID(N'dbo.TeamMembers')
              AND columnInfo.[name] = N'DepartmentId';

            IF @departmentForeignKey IS NOT NULL
            BEGIN
                DECLARE @dropDepartmentForeignKeySql nvarchar(512) =
                    N'ALTER TABLE [dbo].[TeamMembers] DROP CONSTRAINT ' + QUOTENAME(@departmentForeignKey);
                EXEC sys.sp_executesql @dropDepartmentForeignKeySql;
            END;

            IF EXISTS (SELECT 1 FROM sys.indexes
                WHERE [object_id] = OBJECT_ID(N'dbo.TeamMembers') AND [name] = N'IX_TeamMembers_DepartmentId')
                DROP INDEX [IX_TeamMembers_DepartmentId] ON [dbo].[TeamMembers];
            ALTER TABLE [dbo].[TeamMembers] DROP COLUMN [DepartmentId];
            """;

        const string finalizeTeamDepartmentSql = """
            IF EXISTS (SELECT 1 FROM [dbo].[Teams] WHERE [DepartmentId] IS NULL)
                THROW 51002, 'One or more teams have no department. Assign every team to a department before upgrading.', 1;

            -- Change nullability before creating dependent keys and indexes.
            -- Also handle a database left with a nullable, indexed column.
            IF EXISTS (SELECT 1 FROM sys.columns
                WHERE [object_id] = OBJECT_ID(N'dbo.Teams') AND [name] = N'DepartmentId' AND [is_nullable] = 1)
            BEGIN
                IF EXISTS (SELECT 1 FROM sys.foreign_keys
                    WHERE [parent_object_id] = OBJECT_ID(N'dbo.Teams') AND [name] = N'FK_Teams_Departments_DepartmentId')
                    ALTER TABLE [dbo].[Teams] DROP CONSTRAINT [FK_Teams_Departments_DepartmentId];
                IF EXISTS (SELECT 1 FROM sys.indexes
                    WHERE [object_id] = OBJECT_ID(N'dbo.Teams') AND [name] = N'IX_Teams_DepartmentId')
                    DROP INDEX [IX_Teams_DepartmentId] ON [dbo].[Teams];
                ALTER TABLE [dbo].[Teams] ALTER COLUMN [DepartmentId] int NOT NULL;
            END;

            IF NOT EXISTS
            (
                SELECT 1
                FROM sys.foreign_keys AS foreignKey
                WHERE foreignKey.[parent_object_id] = OBJECT_ID(N'dbo.Teams')
                  AND foreignKey.[name] = N'FK_Teams_Departments_DepartmentId'
            )
            BEGIN
                ALTER TABLE [dbo].[Teams]
                    ADD CONSTRAINT [FK_Teams_Departments_DepartmentId]
                    FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Departments] ([Id])
                    ON DELETE NO ACTION;
            END;

            IF NOT EXISTS
            (
                SELECT 1
                FROM sys.indexes
                WHERE [name] = N'IX_Teams_DepartmentId'
                  AND [object_id] = OBJECT_ID(N'dbo.Teams')
            )
                CREATE INDEX [IX_Teams_DepartmentId] ON [dbo].[Teams] ([DepartmentId]);

            """;

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            // Most startups need no upgrade. Do not submit ALTER TABLE batches or
            // scan Teams while other application sessions are using this schema.
            var ready = await db.Database.SqlQueryRaw<int>("""
                SELECT CASE WHEN EXISTS
                (
                    SELECT 1 FROM sys.columns
                    WHERE [object_id] = OBJECT_ID(N'dbo.Teams')
                      AND [name] = N'DepartmentId' AND [is_nullable] = 0
                )
                AND COL_LENGTH(N'dbo.TeamMembers', N'DepartmentId') IS NULL
                AND EXISTS
                (
                    SELECT 1 FROM sys.foreign_keys
                    WHERE [parent_object_id] = OBJECT_ID(N'dbo.Teams')
                      AND [name] = N'FK_Teams_Departments_DepartmentId'
                )
                AND EXISTS
                (
                    SELECT 1 FROM sys.indexes
                    WHERE [object_id] = OBJECT_ID(N'dbo.Teams')
                      AND [name] = N'IX_Teams_DepartmentId'
                ) THEN 1 ELSE 0 END AS [Value]
                """).SingleAsync(cancellationToken);
            if (ready == 1) return;

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(addTeamDepartmentColumnSql, cancellationToken);
            var legacyDepartmentColumn = await db.Database
                .SqlQueryRaw<int?>("SELECT CAST(COL_LENGTH(N'dbo.TeamMembers', N'DepartmentId') AS int) AS [Value]")
                .SingleAsync(cancellationToken);
            if (legacyDepartmentColumn is not null)
                await db.Database.ExecuteSqlRawAsync(migrateLegacyDepartmentSql, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(finalizeTeamDepartmentSql, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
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
        // Retain the existing permission ID and assignments as Edit. New actions are
        // deliberately unassigned and must be approved through Role permissions.
        if (existing.TryGetValue("projects.manage", out var legacy) && !existing.ContainsKey("projects.edit"))
        {
            legacy.Key = "projects.edit";
            existing.Remove("projects.manage");
            existing.Add(legacy.Key, legacy);
        }
        foreach (var item in PermissionCatalog)
        {
            if (!existing.ContainsKey(item.Key)) db.Permissions.Add(new Permission { Key = item.Key, Name = item.Name, Module = item.Module, Description = item.Description, SortOrder = item.SortOrder });
            // Correct the narrowed setup description without changing any role/team assignments.
            else if (item.Key == "externalreviews.setup") existing[item.Key].Description = item.Description;
            else if (item.Key is "projects.edit" or "projects.create" or "tasks.create")
            {
                var definition = existing[item.Key];
                definition.Name = item.Name;
                definition.Description = item.Description;
                definition.SortOrder = item.SortOrder;
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        // Permission assignments are administrator-managed data. Startup may add missing catalog definitions, but must never grant or restore role/team assignments.
    }
}
