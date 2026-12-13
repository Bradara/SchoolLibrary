using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAnswerCodeLanguage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodeLanguage",
                table: "AttemptAnswers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // The programs already handed in (code questions are type 7) were written in the question's language
            migrationBuilder.Sql("""
                UPDATE "AttemptAnswers" AS a
                SET "CodeLanguage" = q."CodeLanguage"
                FROM "Questions" AS q
                WHERE q."Id" = a."QuestionId" AND q."Type" = 7 AND a."ResponseText" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CodeLanguage",
                table: "AttemptAnswers");
        }
    }
}
