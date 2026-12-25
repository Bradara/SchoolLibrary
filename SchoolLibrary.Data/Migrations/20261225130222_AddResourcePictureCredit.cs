using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResourcePictureCredit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PictureAuthor",
                table: "Resources",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PictureLicense",
                table: "Resources",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PictureLicenseUrl",
                table: "Resources",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PictureLookupOn",
                table: "Resources",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PictureSourceUrl",
                table: "Resources",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Resources_PictureCredit",
                table: "Resources",
                sql: "(\"PictureSourceUrl\" IS NULL AND \"PictureAuthor\" IS NULL AND \"PictureLicense\" IS NULL AND \"PictureLicenseUrl\" IS NULL) OR (\"PictureKey\" IS NOT NULL AND \"PictureSourceUrl\" IS NOT NULL AND \"PictureAuthor\" IS NOT NULL AND \"PictureLicense\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Resources_PictureCredit",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureAuthor",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureLicense",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureLicenseUrl",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureLookupOn",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "PictureSourceUrl",
                table: "Resources");
        }
    }
}
