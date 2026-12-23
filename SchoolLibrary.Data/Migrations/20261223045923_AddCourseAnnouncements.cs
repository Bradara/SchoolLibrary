using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseAnnouncements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAnnouncements",
                table: "CourseTopics",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The courses made before this get their announcements topic: first, before their own topics
            migrationBuilder.Sql("""
                UPDATE "CourseTopics" SET "Order" = "Order" + 1;
                INSERT INTO "CourseTopics" ("CourseId", "Order", "Title", "IsHidden", "IsAnnouncements")
                SELECT "Id", 1, 'Обявления', FALSE, TRUE FROM "Courses";
                """);

            migrationBuilder.CreateTable(
                name: "CourseAnnouncements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CourseId = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    AuthorId = table.Column<string>(type: "text", nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EditedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseAnnouncements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseAnnouncements_AspNetUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CourseAnnouncements_Courses_CourseId",
                        column: x => x.CourseId,
                        principalTable: "Courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CourseTopics_CourseId_Announcements",
                table: "CourseTopics",
                column: "CourseId",
                unique: true,
                filter: "\"IsAnnouncements\"");

            migrationBuilder.CreateIndex(
                name: "IX_CourseAnnouncements_AuthorId",
                table: "CourseAnnouncements",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseAnnouncements_CourseId_CreatedOn",
                table: "CourseAnnouncements",
                columns: new[] { "CourseId", "CreatedOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The announcements topics become ordinary topics, so nothing placed in them is lost
            migrationBuilder.DropTable(
                name: "CourseAnnouncements");

            migrationBuilder.DropIndex(
                name: "IX_CourseTopics_CourseId_Announcements",
                table: "CourseTopics");

            migrationBuilder.DropColumn(
                name: "IsAnnouncements",
                table: "CourseTopics");
        }
    }
}
