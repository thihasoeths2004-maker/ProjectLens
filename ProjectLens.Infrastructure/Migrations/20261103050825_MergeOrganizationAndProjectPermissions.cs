using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MergeOrganizationAndProjectPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Refuse ambiguous data rather than silently merge roles/phases or reassign teams.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Roles] WHERE LEN(LTRIM(RTRIM([Name]))) = 0 OR DATALENGTH([Name]) > 400)
                    THROW 51010, 'Role names must be nonblank and at most 200 characters before upgrading.', 1;
                IF EXISTS (SELECT 1 FROM [PhaseMasters] WHERE LEN(LTRIM(RTRIM([Name]))) = 0 OR DATALENGTH([Name]) > 200)
                    THROW 51011, 'Phase names must be nonblank and at most 100 characters before upgrading.', 1;
                IF EXISTS (SELECT 1 FROM [Roles] GROUP BY UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) HAVING COUNT(*) > 1)
                    THROW 51012, 'Duplicate role names must be resolved before upgrading.', 1;
                IF EXISTS (SELECT 1 FROM [PhaseMasters] GROUP BY UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS) HAVING COUNT(*) > 1)
                    THROW 51013, 'Duplicate phase names must be resolved before upgrading.', 1;
                EXEC(N'IF EXISTS (SELECT 1 FROM [TeamMembers] GROUP BY [TeamId] HAVING COUNT(DISTINCT [DepartmentId]) > 1)
                    THROW 51014, ''A team has memberships in multiple departments. Resolve those assignments before upgrading.'', 1;');
                """);

            migrationBuilder.AddColumn<int>(name: "DepartmentId", table: "Teams", type: "int", nullable: true);
            // Dynamic SQL also allows EF's idempotent script to compile against the old schema.
            migrationBuilder.Sql("""
                EXEC(N'
                    UPDATE team SET [DepartmentId] = member.[DepartmentId]
                    FROM [Teams] AS team
                    INNER JOIN (SELECT [TeamId], MIN([DepartmentId]) AS [DepartmentId]
                        FROM [TeamMembers] GROUP BY [TeamId]) AS member ON member.[TeamId] = team.[Id];
                    IF EXISTS (SELECT 1 FROM [Teams] WHERE [DepartmentId] IS NULL)
                        THROW 51015, ''A team has no existing department assignment. Assign it before upgrading; no department will be guessed.'', 1;
                ');
                """);
            migrationBuilder.AlterColumn<int>(name: "DepartmentId", table: "Teams", type: "int",
                nullable: false, oldClrType: typeof(int), oldType: "int", oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectPhases_PhaseMasters_PhaseMasterId",
                table: "ProjectPhases");

            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_Departments_DepartmentId",
                table: "TeamMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_TeamMembers_DepartmentId",
                table: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_PermissionId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "TeamMembers");

            migrationBuilder.AddColumn<bool>(
                name: "IsDelegated",
                table: "RoleTeamPermissions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "RoleTeamPermissions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StaffId",
                table: "RoleTeamPermissions",
                type: "int",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Roles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "PhaseMasters",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "Roles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                computedColumnSql: "UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS)",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "PhaseMasters",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                computedColumnSql: "UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Teams_DepartmentId",
                table: "Teams",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_ProjectId",
                table: "RoleTeamPermissions",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_PermissionId",
                table: "RoleTeamPermissions",
                columns: new[] { "RoleId", "TeamId", "PermissionId" },
                unique: true,
                filter: "[ProjectId] IS NULL AND [StaffId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_ProjectId_PermissionId",
                table: "RoleTeamPermissions",
                columns: new[] { "RoleId", "TeamId", "ProjectId", "PermissionId" },
                unique: true,
                filter: "[ProjectId] IS NOT NULL AND [StaffId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_StaffId_TeamId_RoleId_PermissionId",
                table: "RoleTeamPermissions",
                columns: new[] { "StaffId", "TeamId", "RoleId", "PermissionId" },
                unique: true,
                filter: "[StaffId] IS NOT NULL AND [ProjectId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_StaffId_TeamId_RoleId_ProjectId_PermissionId",
                table: "RoleTeamPermissions",
                columns: new[] { "StaffId", "TeamId", "RoleId", "ProjectId", "PermissionId" },
                unique: true,
                filter: "[StaffId] IS NOT NULL AND [ProjectId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Roles_NormalizedName",
                table: "Roles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Roles_Name",
                table: "Roles",
                sql: "LEN(LTRIM(RTRIM([Name]))) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_PhaseMasters_NormalizedName",
                table: "PhaseMasters",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters",
                sql: "LEN(LTRIM(RTRIM([Name]))) > 0");

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectPhases_PhaseMasters_PhaseMasterId",
                table: "ProjectPhases",
                column: "PhaseMasterId",
                principalTable: "PhaseMasters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RoleTeamPermissions_Projects_ProjectId",
                table: "RoleTeamPermissions",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_RoleTeamPermissions_Staffs_StaffId",
                table: "RoleTeamPermissions",
                column: "StaffId",
                principalTable: "Staffs",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Teams_Departments_DepartmentId",
                table: "Teams",
                column: "DepartmentId",
                principalTable: "Departments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [RoleTeamPermissions] WHERE [ProjectId] IS NOT NULL OR [StaffId] IS NOT NULL OR [IsDelegated] = 1)
                    THROW 51016, 'Scoped/delegated permissions cannot be converted to broad role grants during rollback.', 1;
                """);
            migrationBuilder.AddColumn<int>(name: "DepartmentId", table: "TeamMembers", type: "int", nullable: true);
            migrationBuilder.Sql("""
                EXEC(N'UPDATE member SET [DepartmentId] = team.[DepartmentId]
                    FROM [TeamMembers] AS member INNER JOIN [Teams] AS team ON team.[Id] = member.[TeamId];');
                """);
            migrationBuilder.AlterColumn<int>(name: "DepartmentId", table: "TeamMembers", type: "int",
                nullable: false, oldClrType: typeof(int), oldType: "int", oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectPhases_PhaseMasters_PhaseMasterId",
                table: "ProjectPhases");

            migrationBuilder.DropForeignKey(
                name: "FK_RoleTeamPermissions_Projects_ProjectId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropForeignKey(
                name: "FK_RoleTeamPermissions_Staffs_StaffId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_Teams_Departments_DepartmentId",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_Teams_DepartmentId",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_ProjectId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_PermissionId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_ProjectId_PermissionId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_StaffId_TeamId_RoleId_PermissionId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropIndex(
                name: "IX_RoleTeamPermissions_StaffId_TeamId_RoleId_ProjectId_PermissionId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropIndex(
                name: "IX_Roles_NormalizedName",
                table: "Roles");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Roles_Name",
                table: "Roles");

            migrationBuilder.DropIndex(
                name: "IX_PhaseMasters_NormalizedName",
                table: "PhaseMasters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PhaseMasters_Name",
                table: "PhaseMasters");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "PhaseMasters");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "IsDelegated",
                table: "RoleTeamPermissions");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "RoleTeamPermissions");

            migrationBuilder.DropColumn(
                name: "StaffId",
                table: "RoleTeamPermissions");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Roles",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "PhaseMasters",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_DepartmentId",
                table: "TeamMembers",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleTeamPermissions_RoleId_TeamId_PermissionId",
                table: "RoleTeamPermissions",
                columns: new[] { "RoleId", "TeamId", "PermissionId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectPhases_PhaseMasters_PhaseMasterId",
                table: "ProjectPhases",
                column: "PhaseMasterId",
                principalTable: "PhaseMasters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_Departments_DepartmentId",
                table: "TeamMembers",
                column: "DepartmentId",
                principalTable: "Departments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
