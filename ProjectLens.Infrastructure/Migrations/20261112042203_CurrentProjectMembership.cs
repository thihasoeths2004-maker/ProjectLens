using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CurrentProjectMembership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemberAssignedProjects_ProjectId",
                table: "MemberAssignedProjects");

            migrationBuilder.AddColumn<bool>(
                name: "IsCurrent",
                table: "MemberAssignedProjects",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql("""
                UPDATE [MemberAssignedProjects] SET [IsCurrent] = 0 WHERE [EndDate] IS NOT NULL;
                WITH RankedAssignments AS (
                    SELECT [Id], ROW_NUMBER() OVER (
                        PARTITION BY [ProjectId], [StaffId] ORDER BY [StartDate] DESC, [Id] DESC) AS [Position]
                    FROM [MemberAssignedProjects] WHERE [EndDate] IS NULL
                )
                UPDATE assignment SET [IsCurrent] = 0, [EndDate] = assignment.[StartDate]
                FROM [MemberAssignedProjects] assignment
                INNER JOIN RankedAssignments ranked ON ranked.[Id] = assignment.[Id]
                WHERE ranked.[Position] > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_MemberAssignedProjects_ProjectId_StaffId",
                table: "MemberAssignedProjects",
                columns: new[] { "ProjectId", "StaffId" },
                unique: true,
                filter: "[IsCurrent] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemberAssignedProjects_ProjectId_StaffId",
                table: "MemberAssignedProjects");

            migrationBuilder.DropColumn(
                name: "IsCurrent",
                table: "MemberAssignedProjects");

            migrationBuilder.CreateIndex(
                name: "IX_MemberAssignedProjects_ProjectId",
                table: "MemberAssignedProjects",
                column: "ProjectId");
        }
    }
}
