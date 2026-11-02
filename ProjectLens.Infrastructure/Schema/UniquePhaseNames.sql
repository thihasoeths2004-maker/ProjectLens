BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [PhaseMasters] WHERE [Name] IS NULL OR LEN(LTRIM(RTRIM([Name]))) = 0 OR DATALENGTH([Name]) > 200)
        THROW 51020, 'Phase names must be non-empty and at most 100 characters. Correct existing names before upgrading.', 1;
    IF EXISTS (SELECT 1 FROM [PhaseMasters] GROUP BY UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) HAVING COUNT(*) > 1)
        THROW 51021, 'Duplicate phase names exist. Reconcile them before upgrading; no phases or project references have been changed.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    ALTER TABLE [ProjectPhases] DROP CONSTRAINT [FK_ProjectPhases_PhaseMasters_PhaseMasterId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[PhaseMasters]') AND [c].[name] = N'Name');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [PhaseMasters] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [PhaseMasters] ALTER COLUMN [Name] nvarchar(100) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    EXEC(N'ALTER TABLE [PhaseMasters] ADD [NormalizedName] AS UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) PERSISTED');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PhaseMasters_NormalizedName] ON [PhaseMasters] ([NormalizedName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    EXEC(N'ALTER TABLE [PhaseMasters] ADD CONSTRAINT [CK_PhaseMasters_Name] CHECK (LEN(LTRIM(RTRIM([Name]))) > 0)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    ALTER TABLE [ProjectPhases] ADD CONSTRAINT [FK_ProjectPhases_PhaseMasters_PhaseMasterId] FOREIGN KEY ([PhaseMasterId]) REFERENCES [PhaseMasters] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102143209_UniquePhaseNames'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261102143209_UniquePhaseNames', N'10.0.9');
END;

COMMIT;
GO

