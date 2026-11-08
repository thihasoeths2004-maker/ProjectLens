SET QUOTED_IDENTIFIER ON;

DECLARE @PhaseMastersId int = OBJECT_ID(N'dbo.PhaseMasters', N'U');
IF @PhaseMastersId IS NULL
    THROW 51022, 'The PhaseMasters table must exist before upgrading phase names.', 1;

DECLARE @OwnTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
IF @OwnTransaction = 1 BEGIN TRANSACTION;

BEGIN TRY
    -- Keep the validation and replacement index in the same write-locked transaction.
    IF EXISTS (
        SELECT 1 FROM [dbo].[PhaseMasters] WITH (TABLOCKX, HOLDLOCK)
        WHERE [Name] IS NULL OR LEN(LTRIM(RTRIM([Name]))) = 0
            OR DATALENGTH(LTRIM(RTRIM([Name]))) > 200
    )
        THROW 51023, 'Correct empty or oversized phase names before upgrading.', 1;

    IF COL_LENGTH(N'dbo.PhaseMasters', N'NormalizedName') IS NOT NULL OR NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE [object_id] = @PhaseMastersId AND [name] = N'IX_PhaseMasters_Name' AND [is_unique] = 1
    )
    BEGIN
        IF EXISTS (
            SELECT 1 FROM [dbo].[PhaseMasters]
            GROUP BY LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS
            HAVING COUNT(*) > 1
        )
            THROW 51024, 'Resolve duplicate phase names before upgrading.', 1;

        DROP INDEX IF EXISTS [IX_PhaseMasters_NormalizedName] ON [dbo].[PhaseMasters];
        DROP INDEX IF EXISTS [IX_PhaseMasters_Name] ON [dbo].[PhaseMasters];
        IF COL_LENGTH(N'dbo.PhaseMasters', N'NormalizedName') IS NOT NULL
            ALTER TABLE [dbo].[PhaseMasters] DROP COLUMN [NormalizedName];
        ALTER TABLE [dbo].[PhaseMasters] DROP CONSTRAINT IF EXISTS [CK_PhaseMasters_Name];

        UPDATE [dbo].[PhaseMasters]
        SET [Name] = LTRIM(RTRIM([Name]))
        WHERE DATALENGTH([Name]) <> DATALENGTH(LTRIM(RTRIM([Name])));

        ALTER TABLE [dbo].[PhaseMasters]
            ALTER COLUMN [Name] nvarchar(100) COLLATE Latin1_General_100_CI_AS NOT NULL;
        ALTER TABLE [dbo].[PhaseMasters]
            ADD CONSTRAINT [CK_PhaseMasters_Name] CHECK (
                LEN(LTRIM(RTRIM([Name]))) > 0
                AND DATALENGTH([Name]) = DATALENGTH(LTRIM(RTRIM([Name])))
            );
        CREATE UNIQUE INDEX [IX_PhaseMasters_Name] ON [dbo].[PhaseMasters] ([Name]);
    END;

    IF @OwnTransaction = 1 COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @OwnTransaction = 1 AND XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
