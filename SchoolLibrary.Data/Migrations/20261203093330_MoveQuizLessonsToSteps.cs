using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <summary>
    /// A practice quiz that pointed at a lesson (Quiz.ResourceId) becomes a step of that lesson, after the
    /// steps it already has, oldest quiz first and at most 30 steps in all. Exam-mode quizzes and links to
    /// resources that are not lessons are not steps and are left out. The column itself is dropped later.
    /// </summary>
    public partial class MoveQuizLessonsToSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Kind 0 = Lesson, Mode 0 = Practice
            migrationBuilder.Sql("""
                INSERT INTO "LessonItems" ("LessonId", "Order", "QuizId")
                SELECT "LessonId", "Order", "QuizId"
                FROM (
                    SELECT q."ResourceId" AS "LessonId",
                           q."Id" AS "QuizId",
                           COALESCE((SELECT MAX(i."Order") FROM "LessonItems" i WHERE i."LessonId" = q."ResourceId"), 0)
                               + ROW_NUMBER() OVER (PARTITION BY q."ResourceId" ORDER BY q."Id") AS "Order",
                           (SELECT COUNT(*) FROM "LessonItems" i WHERE i."LessonId" = q."ResourceId")
                               + ROW_NUMBER() OVER (PARTITION BY q."ResourceId" ORDER BY q."Id") AS "Total"
                    FROM "Quizzes" q
                    JOIN "Resources" r ON r."Id" = q."ResourceId"
                    WHERE r."Kind" = 0
                      AND q."Mode" = 0
                      AND NOT EXISTS (SELECT 1 FROM "LessonItems" i WHERE i."LessonId" = q."ResourceId" AND i."QuizId" = q."Id")
                ) moved
                WHERE "Total" <= 30;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The steps stay: they cannot be told apart from steps a teacher added, and Quiz.ResourceId still holds the old link
        }
    }
}
