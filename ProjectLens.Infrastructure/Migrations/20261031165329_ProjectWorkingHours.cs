using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProjectWorkingHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "SystemSettings",
                type: "int",
                nullable: true);

            // Expand the old global value into one setting per existing project before
            // removing the key/description. Invalid or missing legacy values use 7.5.
            ExecuteDeferred(migrationBuilder, """
                DECLARE @hours decimal(4,2) = COALESCE((
                    SELECT TOP (1) TRY_CONVERT(decimal(4,2), REPLACE([Value], ',', '.'))
                    FROM [SystemSettings]
                    WHERE [Key] = N'WorkingHoursPerDay'
                      AND TRY_CONVERT(decimal(18,6), REPLACE([Value], ',', '.')) > 0
                      AND TRY_CONVERT(decimal(18,6), REPLACE([Value], ',', '.')) <= 24
                      AND TRY_CONVERT(decimal(4,2), REPLACE([Value], ',', '.')) > 0
                    ORDER BY [Id]
                ), 7.50);
                DELETE FROM [SystemSettings];
                INSERT INTO [SystemSettings] ([ProjectId], [Key], [Value], [Description])
                    SELECT [Id], N'WorkingHoursPerDay', CONVERT(nvarchar(32), @hours), NULL
                    FROM [Projects];
                """);

            migrationBuilder.DropColumn(
                name: "Description",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "Key",
                table: "SystemSettings");

            migrationBuilder.AlterColumn<decimal>(
                name: "Value",
                table: "SystemSettings",
                type: "decimal(4,2)",
                precision: 4,
                scale: 2,
                nullable: false,
                defaultValue: 7.5m,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<int>(
                name: "ProjectId",
                table: "SystemSettings",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemSettings_ProjectId",
                table: "SystemSettings",
                column: "ProjectId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SystemSettings_WorkingHours",
                table: "SystemSettings",
                sql: "[Value] > 0 AND [Value] <= 24");

            migrationBuilder.AddForeignKey(
                name: "FK_SystemSettings_Projects_ProjectId",
                table: "SystemSettings",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The global schema can keep only one project's value on rollback.
            ExecuteDeferred(migrationBuilder, """
                DELETE FROM [SystemSettings]
                WHERE [Id] <> (SELECT TOP (1) [Id] FROM [SystemSettings] ORDER BY [ProjectId]);
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_SystemSettings_Projects_ProjectId",
                table: "SystemSettings");

            migrationBuilder.DropIndex(
                name: "IX_SystemSettings_ProjectId",
                table: "SystemSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SystemSettings_WorkingHours",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "SystemSettings");

            migrationBuilder.AlterColumn<string>(
                name: "Value",
                table: "SystemSettings",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(4,2)",
                oldPrecision: 4,
                oldScale: 2,
                oldDefaultValue: 7.5m);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "SystemSettings",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Key",
                table: "SystemSettings",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            ExecuteDeferred(migrationBuilder, """
                UPDATE [SystemSettings] SET [Key] = N'WorkingHoursPerDay';
                IF NOT EXISTS (SELECT 1 FROM [SystemSettings])
                    INSERT INTO [SystemSettings] ([Key], [Value], [Description])
                    VALUES (N'WorkingHoursPerDay', N'7.5', NULL);
                """);
        }

        // Delay column resolution until earlier schema changes have run. This also
        // lets the generated idempotent script skip already-applied legacy SQL.
        private static void ExecuteDeferred(MigrationBuilder migrationBuilder, string sql) =>
            migrationBuilder.Sql("EXEC(N'" + sql.Replace("'", "''") + "');");
    }
}
