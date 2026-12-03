using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLessonItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LessonItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LessonId = table.Column<int>(type: "integer", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    ResourceId = table.Column<int>(type: "integer", nullable: true),
                    QuizId = table.Column<int>(type: "integer", nullable: true),
                    ExamAssignmentId = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonItems", x => x.Id);
                    table.CheckConstraint("CK_LessonItems_NotSelf", "\"ResourceId\" IS NULL OR \"ResourceId\" <> \"LessonId\"");
                    table.CheckConstraint("CK_LessonItems_OneTarget", "(CASE WHEN \"ResourceId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"QuizId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"ExamAssignmentId\" IS NULL THEN 0 ELSE 1 END) = 1");
                    table.CheckConstraint("CK_LessonItems_Order", "\"Order\" >= 1");
                    table.ForeignKey(
                        name: "FK_LessonItems_ExamAssignments_ExamAssignmentId",
                        column: x => x.ExamAssignmentId,
                        principalTable: "ExamAssignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonItems_Quizzes_QuizId",
                        column: x => x.QuizId,
                        principalTable: "Quizzes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonItems_Resources_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Resources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonItems_Resources_ResourceId",
                        column: x => x.ResourceId,
                        principalTable: "Resources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_ExamAssignmentId",
                table: "LessonItems",
                column: "ExamAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_LessonId_ExamAssignmentId",
                table: "LessonItems",
                columns: new[] { "LessonId", "ExamAssignmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_LessonId_Order",
                table: "LessonItems",
                columns: new[] { "LessonId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_LessonId_QuizId",
                table: "LessonItems",
                columns: new[] { "LessonId", "QuizId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_LessonId_ResourceId",
                table: "LessonItems",
                columns: new[] { "LessonId", "ResourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_QuizId",
                table: "LessonItems",
                column: "QuizId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonItems_ResourceId",
                table: "LessonItems",
                column: "ResourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LessonItems");
        }
    }
}
