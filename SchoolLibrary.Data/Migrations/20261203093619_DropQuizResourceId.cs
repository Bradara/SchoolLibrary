using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropQuizResourceId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Quizzes_Resources_ResourceId",
                table: "Quizzes");

            migrationBuilder.DropIndex(
                name: "IX_Quizzes_ResourceId",
                table: "Quizzes");

            migrationBuilder.DropColumn(
                name: "ResourceId",
                table: "Quizzes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ResourceId",
                table: "Quizzes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_ResourceId",
                table: "Quizzes",
                column: "ResourceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Quizzes_Resources_ResourceId",
                table: "Quizzes",
                column: "ResourceId",
                principalTable: "Resources",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
