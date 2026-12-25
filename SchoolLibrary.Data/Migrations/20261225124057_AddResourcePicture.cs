using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResourcePicture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PictureContentType",
                table: "Resources",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PictureKey",
                table: "Resources",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_PictureKey",
                table: "Resources",
                column: "PictureKey",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Resources_Picture",
                table: "Resources",
                sql: "(\"PictureKey\" IS NULL) = (\"PictureContentType\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Resources_PictureContentType",
                table: "Resources",
                sql: "\"PictureContentType\" IN ('image/png', 'image/jpeg', 'image/webp')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Resources_PictureKey",
                table: "Resources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Resources_Picture",
                table: "Resources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Resources_PictureContentType",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureContentType",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureKey",
                table: "Resources");
        }
    }
}
