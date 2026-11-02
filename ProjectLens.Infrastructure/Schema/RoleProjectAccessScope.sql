BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    DROP INDEX [IX_RoleTeamPermissions_RoleId_TeamId_PermissionId] ON [RoleTeamPermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    ALTER TABLE [RoleTeamPermissions] ADD [IsDelegated] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    ALTER TABLE [RoleTeamPermissions] ADD [ProjectId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    CREATE INDEX [IX_RoleTeamPermissions_ProjectId] ON [RoleTeamPermissions] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_RoleId_TeamId_PermissionId] ON [RoleTeamPermissions] ([RoleId], [TeamId], [PermissionId]) WHERE [ProjectId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_RoleId_TeamId_ProjectId_PermissionId] ON [RoleTeamPermissions] ([RoleId], [TeamId], [ProjectId], [PermissionId]) WHERE [ProjectId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    ALTER TABLE [RoleTeamPermissions] ADD CONSTRAINT [FK_RoleTeamPermissions_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261031191907_RoleProjectAccessScope'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261031191907_RoleProjectAccessScope', N'10.0.9');
END;

COMMIT;
GO

