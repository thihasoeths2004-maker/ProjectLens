using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectLens.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddingReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_TaskDetails_Id_ProjectPhaseId",
                table: "TaskDetails",
                columns: new[] { "Id", "ProjectPhaseId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ProjectPhases_Id_ProjectId",
                table: "ProjectPhases",
                columns: new[] { "Id", "ProjectId" });

            migrationBuilder.CreateTable(
                name: "ExternalReviewPhases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReportLabel = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Color = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: true),
                    AutomaticColor = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalReviewPhases", x => x.Id);
                    table.CheckConstraint("CK_ExternalReviewPhases_Code", "[Code] <> N'' AND DATALENGTH([Code]) = DATALENGTH(LTRIM(RTRIM([Code])))");
                    table.CheckConstraint("CK_ExternalReviewPhases_Name", "[Name] <> N'' AND DATALENGTH([Name]) = DATALENGTH(LTRIM(RTRIM([Name])))");
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhases_Staffs_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhases_Staffs_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExternalReviewPhaseCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReviewPhaseId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    NameJa = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    NameEn = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedById = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalReviewPhaseCategories", x => x.Id);
                    table.UniqueConstraint("AK_ExternalReviewPhaseCategories_Id_ReviewPhaseId", x => new { x.Id, x.ReviewPhaseId });
                    table.CheckConstraint("CK_ExternalReviewPhaseCategories_Code", "[Code] <> N'' AND DATALENGTH([Code]) = DATALENGTH(LTRIM(RTRIM([Code])))");
                    table.CheckConstraint("CK_ExternalReviewPhaseCategories_NameJa", "[NameJa] <> N'' AND DATALENGTH([NameJa]) = DATALENGTH(LTRIM(RTRIM([NameJa])))");
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseCategories_ExternalReviewPhases_ReviewPhaseId",
                        column: x => x.ReviewPhaseId,
                        principalTable: "ExternalReviewPhases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseCategories_Staffs_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseCategories_Staffs_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExternalReviewPhaseMappings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProjectPhaseId = table.Column<int>(type: "int", nullable: false),
                    ReviewPhaseId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedById = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalReviewPhaseMappings", x => x.Id);
                    table.UniqueConstraint("AK_ExternalReviewPhaseMappings_ProjectPhaseId_ReviewPhaseId", x => new { x.ProjectPhaseId, x.ReviewPhaseId });
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseMappings_ExternalReviewPhases_ReviewPhaseId",
                        column: x => x.ReviewPhaseId,
                        principalTable: "ExternalReviewPhases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseMappings_ProjectPhases_ProjectPhaseId",
                        column: x => x.ProjectPhaseId,
                        principalTable: "ProjectPhases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseMappings_Staffs_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviewPhaseMappings_Staffs_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExternalReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProjectId = table.Column<int>(type: "int", nullable: false),
                    TaskDetailId = table.Column<int>(type: "int", nullable: false),
                    ProjectPhaseId = table.Column<int>(type: "int", nullable: false),
                    ReviewPhaseId = table.Column<int>(type: "int", nullable: false),
                    ReviewPhaseCategoryId = table.Column<int>(type: "int", nullable: false),
                    MemberId = table.Column<int>(type: "int", nullable: false),
                    ReviewNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    ReviewDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReviewPoint = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedById = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedById = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalReviews", x => x.Id);
                    table.CheckConstraint("CK_ExternalReviews_ReviewNo", "[ReviewNo] <> N'' AND DATALENGTH([ReviewNo]) = DATALENGTH(LTRIM(RTRIM([ReviewNo])))");
                    table.ForeignKey(
                        name: "FK_ExternalReviews_ExternalReviewPhaseCategories_ReviewPhaseCategoryId_ReviewPhaseId",
                        columns: x => new { x.ReviewPhaseCategoryId, x.ReviewPhaseId },
                        principalTable: "ExternalReviewPhaseCategories",
                        principalColumns: new[] { "Id", "ReviewPhaseId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_ExternalReviewPhaseMappings_ProjectPhaseId_ReviewPhaseId",
                        columns: x => new { x.ProjectPhaseId, x.ReviewPhaseId },
                        principalTable: "ExternalReviewPhaseMappings",
                        principalColumns: new[] { "ProjectPhaseId", "ReviewPhaseId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_ProjectPhases_ProjectPhaseId_ProjectId",
                        columns: x => new { x.ProjectPhaseId, x.ProjectId },
                        principalTable: "ProjectPhases",
                        principalColumns: new[] { "Id", "ProjectId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_Staffs_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_Staffs_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_Staffs_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Staffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExternalReviews_TaskDetails_TaskDetailId_ProjectPhaseId",
                        columns: x => new { x.TaskDetailId, x.ProjectPhaseId },
                        principalTable: "TaskDetails",
                        principalColumns: new[] { "Id", "ProjectPhaseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseCategories_CreatedById",
                table: "ExternalReviewPhaseCategories",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseCategories_ReviewPhaseId_Code",
                table: "ExternalReviewPhaseCategories",
                columns: new[] { "ReviewPhaseId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseCategories_ReviewPhaseId_NameJa",
                table: "ExternalReviewPhaseCategories",
                columns: new[] { "ReviewPhaseId", "NameJa" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseCategories_UpdatedById",
                table: "ExternalReviewPhaseCategories",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseMappings_CreatedById",
                table: "ExternalReviewPhaseMappings",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseMappings_ProjectPhaseId",
                table: "ExternalReviewPhaseMappings",
                column: "ProjectPhaseId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseMappings_ReviewPhaseId",
                table: "ExternalReviewPhaseMappings",
                column: "ReviewPhaseId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhaseMappings_UpdatedById",
                table: "ExternalReviewPhaseMappings",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhases_Code",
                table: "ExternalReviewPhases",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhases_CreatedById",
                table: "ExternalReviewPhases",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviewPhases_UpdatedById",
                table: "ExternalReviewPhases",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_CreatedById",
                table: "ExternalReviews",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_MemberId",
                table: "ExternalReviews",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_ProjectId_ReviewDate",
                table: "ExternalReviews",
                columns: new[] { "ProjectId", "ReviewDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_ProjectId_ReviewNo",
                table: "ExternalReviews",
                columns: new[] { "ProjectId", "ReviewNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_ProjectPhaseId_ProjectId",
                table: "ExternalReviews",
                columns: new[] { "ProjectPhaseId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_ProjectPhaseId_ReviewPhaseId",
                table: "ExternalReviews",
                columns: new[] { "ProjectPhaseId", "ReviewPhaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_ReviewPhaseCategoryId_ReviewPhaseId",
                table: "ExternalReviews",
                columns: new[] { "ReviewPhaseCategoryId", "ReviewPhaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_TaskDetailId_ProjectPhaseId",
                table: "ExternalReviews",
                columns: new[] { "TaskDetailId", "ProjectPhaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalReviews_UpdatedById",
                table: "ExternalReviews",
                column: "UpdatedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExternalReviews");

            migrationBuilder.DropTable(
                name: "ExternalReviewPhaseCategories");

            migrationBuilder.DropTable(
                name: "ExternalReviewPhaseMappings");

            migrationBuilder.DropTable(
                name: "ExternalReviewPhases");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_TaskDetails_Id_ProjectPhaseId",
                table: "TaskDetails");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ProjectPhases_Id_ProjectId",
                table: "ProjectPhases");
        }
    }
}
