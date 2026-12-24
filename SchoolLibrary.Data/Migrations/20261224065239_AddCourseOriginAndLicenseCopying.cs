using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseOriginAndLicenseCopying : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowsCopying",
                table: "Licenses",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The standard licenses that let another teacher copy and change the material; one the administrator added
            // stays "no" until they decide
            migrationBuilder.Sql("""
                UPDATE "Licenses" SET "AllowsCopying" = TRUE
                WHERE "Name" IN ('Собствен материал', 'Обществено достояние', 'CC0 1.0', 'CC BY 4.0', 'CC BY-SA 4.0',
                    'CC BY-NC 4.0', 'CC BY-NC-SA 4.0', 'Свободен за образователна употреба', 'CC BY 3.0', 'MIT',
                    'Apache 2.0', 'GPL 2.0', 'CC BY-SA 2.0', 'Лиценз на GeoGebra');
                """);

            migrationBuilder.AddColumn<int>(
                name: "BasedOnCourseId",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BasedOnOwnerId",
                table: "Courses",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BasedOnTitle",
                table: "Courses",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Courses_BasedOnCourseId",
                table: "Courses",
                column: "BasedOnCourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Courses_BasedOnOwnerId",
                table: "Courses",
                column: "BasedOnOwnerId");

            migrationBuilder.AddForeignKey(
                name: "FK_Courses_AspNetUsers_BasedOnOwnerId",
                table: "Courses",
                column: "BasedOnOwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Courses_Courses_BasedOnCourseId",
                table: "Courses",
                column: "BasedOnCourseId",
                principalTable: "Courses",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Courses_AspNetUsers_BasedOnOwnerId",
                table: "Courses");

            migrationBuilder.DropForeignKey(
                name: "FK_Courses_Courses_BasedOnCourseId",
                table: "Courses");

            migrationBuilder.DropIndex(
                name: "IX_Courses_BasedOnCourseId",
                table: "Courses");

            migrationBuilder.DropIndex(
                name: "IX_Courses_BasedOnOwnerId",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "AllowsCopying",
                table: "Licenses");

            migrationBuilder.DropColumn(
                name: "BasedOnCourseId",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "BasedOnOwnerId",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "BasedOnTitle",
                table: "Courses");
        }
    }
}
