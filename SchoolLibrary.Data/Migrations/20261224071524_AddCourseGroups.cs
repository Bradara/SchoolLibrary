using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SchoolLibrary.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupId",
                table: "CourseMembers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CourseGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CourseId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseGroups_Courses_CourseId",
                        column: x => x.CourseId,
                        principalTable: "Courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CourseItemGroups",
                columns: table => new
                {
                    GroupId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseItemGroups", x => new { x.GroupId, x.ItemId });
                    table.ForeignKey(
                        name: "FK_CourseItemGroups_CourseGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "CourseGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CourseItemGroups_CourseItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "CourseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CourseTopicGroups",
                columns: table => new
                {
                    GroupId = table.Column<int>(type: "integer", nullable: false),
                    TopicId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseTopicGroups", x => new { x.GroupId, x.TopicId });
                    table.ForeignKey(
                        name: "FK_CourseTopicGroups_CourseGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "CourseGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CourseTopicGroups_CourseTopics_TopicId",
                        column: x => x.TopicId,
                        principalTable: "CourseTopics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CourseMembers_GroupId",
                table: "CourseMembers",
                column: "GroupId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CourseMembers_GroupStudent",
                table: "CourseMembers",
                sql: "\"GroupId\" IS NULL OR \"Role\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CourseGroups_CourseId_Name",
                table: "CourseGroups",
                columns: new[] { "CourseId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CourseItemGroups_ItemId",
                table: "CourseItemGroups",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseTopicGroups_TopicId",
                table: "CourseTopicGroups",
                column: "TopicId");

            migrationBuilder.AddForeignKey(
                name: "FK_CourseMembers_CourseGroups_GroupId",
                table: "CourseMembers",
                column: "GroupId",
                principalTable: "CourseGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CourseMembers_CourseGroups_GroupId",
                table: "CourseMembers");

            migrationBuilder.DropTable(
                name: "CourseItemGroups");

            migrationBuilder.DropTable(
                name: "CourseTopicGroups");

            migrationBuilder.DropTable(
                name: "CourseGroups");

            migrationBuilder.DropIndex(
                name: "IX_CourseMembers_GroupId",
                table: "CourseMembers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CourseMembers_GroupStudent",
                table: "CourseMembers");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "CourseMembers");
        }
    }
}
