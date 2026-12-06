using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddingAtlasAi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AuthenticationVersion",
                table: "Staffs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "CompanyEmail",
                table: "Staffs",
                type: "varchar(254)",
                unicode: false,
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecoveryEmailChangeId",
                table: "Staffs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecoveryEmailVersion",
                table: "Staffs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GitHubCopilotConnections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StaffId = table.Column<int>(type: "int", nullable: false),
                    GitHubLogin = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProtectedAccessToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProtectedRefreshToken = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AccessTokenExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RefreshTokenExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ConnectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubCopilotConnections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubCopilotConnections_Staffs_StaffId",
                        column: x => x.StaffId,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PasswordRecoveryRateLimits",
                columns: table => new
                {
                    EmailDigest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    WindowStartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SendCount = table.Column<int>(type: "int", nullable: false),
                    FailedAttempts = table.Column<int>(type: "int", nullable: false),
                    LastSentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastSendOperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastFailedAttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordRecoveryRateLimits", x => x.EmailDigest);
                    table.CheckConstraint("CK_PasswordRecoveryRateLimits_Counters", "[SendCount] >= 0 AND [FailedAttempts] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "PasswordRecoverySessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StaffId = table.Column<int>(type: "int", nullable: false),
                    CompanyEmail = table.Column<string>(type: "varchar(254)", unicode: false, maxLength: 254, nullable: false),
                    RecoveryEmailVersion = table.Column<int>(type: "int", nullable: false),
                    AuthenticationVersion = table.Column<int>(type: "int", nullable: false),
                    OtpDigest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    OtpIssueId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    OtpExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SessionExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastSentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SendCount = table.Column<int>(type: "int", nullable: false),
                    FailedAttempts = table.Column<int>(type: "int", nullable: false),
                    VerifiedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResetTokenDigest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    ResetExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ConsumedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    InvalidatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordRecoverySessions", x => x.Id);
                    table.CheckConstraint("CK_PasswordRecoverySessions_Counters", "[SendCount] >= 0 AND [FailedAttempts] >= 0");
                    table.ForeignKey(
                        name: "FK_PasswordRecoverySessions_Staffs_StaffId",
                        column: x => x.StaffId,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Staffs_CompanyEmail",
                table: "Staffs",
                column: "CompanyEmail",
                unique: true,
                filter: "[CompanyEmail] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubCopilotConnections_StaffId",
                table: "GitHubCopilotConnections",
                column: "StaffId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PasswordRecoveryRateLimits_WindowStartedAtUtc",
                table: "PasswordRecoveryRateLimits",
                column: "WindowStartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_PasswordRecoverySessions_SessionExpiresAtUtc",
                table: "PasswordRecoverySessions",
                column: "SessionExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_PasswordRecoverySessions_StaffId_SessionExpiresAtUtc",
                table: "PasswordRecoverySessions",
                columns: new[] { "StaffId", "SessionExpiresAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GitHubCopilotConnections");

            migrationBuilder.DropTable(
                name: "PasswordRecoveryRateLimits");

            migrationBuilder.DropTable(
                name: "PasswordRecoverySessions");

            migrationBuilder.DropIndex(
                name: "IX_Staffs_CompanyEmail",
                table: "Staffs");

            migrationBuilder.DropColumn(
                name: "AuthenticationVersion",
                table: "Staffs");

            migrationBuilder.DropColumn(
                name: "CompanyEmail",
                table: "Staffs");

            migrationBuilder.DropColumn(
                name: "RecoveryEmailChangeId",
                table: "Staffs");

            migrationBuilder.DropColumn(
                name: "RecoveryEmailVersion",
                table: "Staffs");
        }
    }
}
