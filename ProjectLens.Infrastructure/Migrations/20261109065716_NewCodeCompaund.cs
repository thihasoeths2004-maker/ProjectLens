using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NewCodeCompaund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PhaseMasters_NormalizedName",
                table: "PhaseMasters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "PhaseMasters");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "PhaseMasters",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                collation: "Latin1_General_100_CI_AS",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.CreateIndex(
                name: "IX_PhaseMasters_Name",
                table: "PhaseMasters",
                column: "Name",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters",
                sql: "LEN(LTRIM(RTRIM([Name]))) > 0 AND DATALENGTH([Name]) = DATALENGTH(LTRIM(RTRIM([Name])))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PhaseMasters_Name",
                table: "PhaseMasters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "PhaseMasters",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldCollation: "Latin1_General_100_CI_AS");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "PhaseMasters",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                computedColumnSql: "UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_PhaseMasters_NormalizedName",
                table: "PhaseMasters",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters",
                sql: "LEN(LTRIM(RTRIM([Name]))) > 0");
        }
    }
}
