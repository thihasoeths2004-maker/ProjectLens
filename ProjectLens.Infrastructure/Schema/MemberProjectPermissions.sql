BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    DROP INDEX [IX_RoleTeamPermissions_RoleId_TeamId_PermissionId] ON [RoleTeamPermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    DROP INDEX [IX_RoleTeamPermissions_RoleId_TeamId_ProjectId_PermissionId] ON [RoleTeamPermissions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    ALTER TABLE [RoleTeamPermissions] ADD [StaffId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_RoleId_TeamId_PermissionId] ON [RoleTeamPermissions] ([RoleId], [TeamId], [PermissionId]) WHERE [ProjectId] IS NULL AND [StaffId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_RoleId_TeamId_ProjectId_PermissionId] ON [RoleTeamPermissions] ([RoleId], [TeamId], [ProjectId], [PermissionId]) WHERE [ProjectId] IS NOT NULL AND [StaffId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_StaffId_TeamId_RoleId_PermissionId] ON [RoleTeamPermissions] ([StaffId], [TeamId], [RoleId], [PermissionId]) WHERE [StaffId] IS NOT NULL AND [ProjectId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RoleTeamPermissions_StaffId_TeamId_RoleId_ProjectId_PermissionId] ON [RoleTeamPermissions] ([StaffId], [TeamId], [RoleId], [ProjectId], [PermissionId]) WHERE [StaffId] IS NOT NULL AND [ProjectId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    ALTER TABLE [RoleTeamPermissions] ADD CONSTRAINT [FK_RoleTeamPermissions_Staffs_StaffId] FOREIGN KEY ([StaffId]) REFERENCES [Staffs] ([Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101160822_MemberProjectPermissions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261101160822_MemberProjectPermissions', N'10.0.9');
END;

COMMIT;
GO

