using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAttemptDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DraftAnswers",
                table: "QuizAttempts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DraftSavedOn",
                table: "QuizAttempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSeenOn",
                table: "QuizAttempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubmittedBy",
                table: "QuizAttempts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuizAttempts_SubmittedBy",
                table: "QuizAttempts",
                sql: "\"SubmittedBy\" BETWEEN 0 AND 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_QuizAttempts_SubmittedBy",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "DraftAnswers",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "DraftSavedOn",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "LastSeenOn",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "SubmittedBy",
                table: "QuizAttempts");
        }
    }
}
