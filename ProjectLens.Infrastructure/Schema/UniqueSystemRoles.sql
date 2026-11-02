BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [Roles] WHERE [Name] IS NULL OR LEN(LTRIM(RTRIM([Name]))) = 0 OR DATALENGTH([Name]) > 400)
        THROW 51010, 'Role names must be non-empty and at most 200 characters. Correct the existing names before upgrading.', 1;
    IF EXISTS (SELECT 1 FROM [Roles] GROUP BY UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) HAVING COUNT(*) > 1)
        THROW 51011, 'Duplicate role names exist. Reconcile their memberships and permission grants before upgrading; no roles have been merged or deleted.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Roles]') AND [c].[name] = N'Name');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [Roles] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [Roles] ALTER COLUMN [Name] nvarchar(200) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    EXEC(N'ALTER TABLE [Roles] ADD [NormalizedName] AS UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) PERSISTED');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Roles_NormalizedName] ON [Roles] ([NormalizedName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    EXEC(N'ALTER TABLE [Roles] ADD CONSTRAINT [CK_Roles_Name] CHECK (LEN(LTRIM(RTRIM([Name]))) > 0)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261101165348_UniqueSystemRoles'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261101165348_UniqueSystemRoles', N'10.0.9');
END;

COMMIT;
GO

