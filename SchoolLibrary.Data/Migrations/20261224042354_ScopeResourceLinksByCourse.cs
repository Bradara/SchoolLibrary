using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScopeResourceLinksByCourse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Resources_CourseId",
                table: "Resources");

            migrationBuilder.DropIndex(
                name: "IX_Resources_NormalizedUrl",
                table: "Resources");

            migrationBuilder.CreateIndex(
                name: "IX_Resources_CourseId_NormalizedUrl",
                table: "Resources",
                columns: new[] { "CourseId", "NormalizedUrl" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_NormalizedUrl",
                table: "Resources",
                column: "NormalizedUrl",
                unique: true,
                filter: "\"CourseId\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Resources_CourseId_NormalizedUrl",
                table: "Resources");

            migrationBuilder.DropIndex(
                name: "IX_Resources_NormalizedUrl",
                table: "Resources");

            migrationBuilder.CreateIndex(
                name: "IX_Resources_CourseId",
                table: "Resources",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Resources_NormalizedUrl",
                table: "Resources",
                column: "NormalizedUrl",
                unique: true);
        }
    }
}
