using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CourseItems_OneTarget",
                table: "CourseItems");

            migrationBuilder.AddColumn<int>(
                name: "AssignmentId",
                table: "CourseItems",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Assignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CourseId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Instructions = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    DueOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AllowLate = table.Column<bool>(type: "boolean", nullable: false),
                    AcceptsText = table.Column<bool>(type: "boolean", nullable: false),
                    AcceptsFiles = table.Column<bool>(type: "boolean", nullable: false),
                    MaxPoints = table.Column<int>(type: "integer", nullable: false),
                    HasGrade = table.Column<bool>(type: "boolean", nullable: false),
                    GradingMethod = table.Column<int>(type: "integer", nullable: false),
                    GradeScaleId = table.Column<int>(type: "integer", nullable: true),
                    IsOpen = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assignments", x => x.Id);
                    table.CheckConstraint("CK_Assignments_Accepts", "\"AcceptsText\" OR \"AcceptsFiles\"");
                    table.CheckConstraint("CK_Assignments_GradingMethod", "\"GradingMethod\" BETWEEN 0 AND 2");
                    table.CheckConstraint("CK_Assignments_MaxPoints", "\"MaxPoints\" BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "FK_Assignments_Courses_CourseId",
                        column: x => x.CourseId,
                        principalTable: "Courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Assignments_GradeScales_GradeScaleId",
                        column: x => x.GradeScaleId,
                        principalTable: "GradeScales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AssignmentFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssignmentId = table.Column<int>(type: "integer", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentFiles", x => x.Id);
                    table.CheckConstraint("CK_AssignmentFiles_Size", "\"SizeBytes\" BETWEEN 1 AND 10485760");
                    table.ForeignKey(
                        name: "FK_AssignmentFiles_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssignmentSubmissions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssignmentId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    SavedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SubmittedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LateBySeconds = table.Column<int>(type: "integer", nullable: true),
                    Points = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ReviewedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentSubmissions", x => x.Id);
                    table.CheckConstraint("CK_AssignmentSubmissions_Late", "\"LateBySeconds\" > 0");
                    table.CheckConstraint("CK_AssignmentSubmissions_Number", "\"Number\" >= 1");
                    table.CheckConstraint("CK_AssignmentSubmissions_Points", "(\"Status\" = 3) = (\"Points\" IS NOT NULL)");
                    table.CheckConstraint("CK_AssignmentSubmissions_PointsRange", "\"Points\" >= 0");
                    table.CheckConstraint("CK_AssignmentSubmissions_Status", "\"Status\" BETWEEN 0 AND 3");
                    table.CheckConstraint("CK_AssignmentSubmissions_SubmittedOn", "(\"Status\" = 0) = (\"SubmittedOn\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_AssignmentSubmissions_AspNetUsers_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AssignmentSubmissions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AssignmentSubmissions_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubmissionFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SubmissionId = table.Column<int>(type: "integer", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubmissionFiles", x => x.Id);
                    table.CheckConstraint("CK_SubmissionFiles_ContentType", "\"ContentType\" IN ('application/pdf', 'image/png', 'image/jpeg', 'image/webp')");
                    table.CheckConstraint("CK_SubmissionFiles_Order", "\"Order\" BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_SubmissionFiles_Size", "\"SizeBytes\" BETWEEN 1 AND 10485760");
                    table.ForeignKey(
                        name: "FK_SubmissionFiles_AssignmentSubmissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalTable: "AssignmentSubmissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CourseItems_AssignmentId",
                table: "CourseItems",
                column: "AssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseItems_TopicId_AssignmentId",
                table: "CourseItems",
                columns: new[] { "TopicId", "AssignmentId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CourseItems_OneTarget",
                table: "CourseItems",
                sql: "(CASE WHEN \"ResourceId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"QuizId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"ExamAssignmentId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"AssignmentId\" IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentFiles_AssignmentId",
                table: "AssignmentFiles",
                column: "AssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentFiles_StorageKey",
                table: "AssignmentFiles",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_CourseId",
                table: "Assignments",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_GradeScaleId",
                table: "Assignments",
                column: "GradeScaleId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_AssignmentId_UserId_Number",
                table: "AssignmentSubmissions",
                columns: new[] { "AssignmentId", "UserId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_Draft",
                table: "AssignmentSubmissions",
                columns: new[] { "AssignmentId", "UserId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_ReviewedById",
                table: "AssignmentSubmissions",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_UserId",
                table: "AssignmentSubmissions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionFiles_StorageKey",
                table: "SubmissionFiles",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionFiles_SubmissionId",
                table: "SubmissionFiles",
                column: "SubmissionId");

            migrationBuilder.AddForeignKey(
                name: "FK_CourseItems_Assignments_AssignmentId",
                table: "CourseItems",
                column: "AssignmentId",
                principalTable: "Assignments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CourseItems_Assignments_AssignmentId",
                table: "CourseItems");

            migrationBuilder.DropTable(
                name: "AssignmentFiles");

            migrationBuilder.DropTable(
                name: "SubmissionFiles");

            migrationBuilder.DropTable(
                name: "AssignmentSubmissions");

            migrationBuilder.DropTable(
                name: "Assignments");

            migrationBuilder.DropIndex(
                name: "IX_CourseItems_AssignmentId",
                table: "CourseItems");

            migrationBuilder.DropIndex(
                name: "IX_CourseItems_TopicId_AssignmentId",
                table: "CourseItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CourseItems_OneTarget",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "AssignmentId",
                table: "CourseItems");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CourseItems_OneTarget",
                table: "CourseItems",
                sql: "(CASE WHEN \"ResourceId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"QuizId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"ExamAssignmentId\" IS NULL THEN 0 ELSE 1 END) = 1");
        }
    }
}
