using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseExams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UserId",
                table: "QuizAttempts",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "SchoolClassId",
                table: "ExamAssignments",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "CourseId",
                table: "ExamAssignments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuizAttempts_ExamAssignmentId_UserId",
                table: "QuizAttempts",
                columns: new[] { "ExamAssignmentId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuizAttempts_UserId",
                table: "QuizAttempts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssignments_CourseId",
                table: "ExamAssignments",
                column: "CourseId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExamAssignments_Target",
                table: "ExamAssignments",
                sql: "(CASE WHEN \"SchoolClassId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"CourseId\" IS NULL THEN 0 ELSE 1 END) = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_ExamAssignments_Courses_CourseId",
                table: "ExamAssignments",
                column: "CourseId",
                principalTable: "Courses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_QuizAttempts_AspNetUsers_UserId",
                table: "QuizAttempts",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExamAssignments_Courses_CourseId",
                table: "ExamAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_QuizAttempts_AspNetUsers_UserId",
                table: "QuizAttempts");

            migrationBuilder.DropIndex(
                name: "IX_QuizAttempts_ExamAssignmentId_UserId",
                table: "QuizAttempts");

            migrationBuilder.DropIndex(
                name: "IX_QuizAttempts_UserId",
                table: "QuizAttempts");

            migrationBuilder.DropIndex(
                name: "IX_ExamAssignments_CourseId",
                table: "ExamAssignments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExamAssignments_Target",
                table: "ExamAssignments");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "CourseId",
                table: "ExamAssignments");

            migrationBuilder.AlterColumn<int>(
                name: "SchoolClassId",
                table: "ExamAssignments",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
