using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaysAI.Teacher.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReusableRubricLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reusable_rubrics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reusable_rubrics", x => x.Id);
                    table.ForeignKey(
                        name: "FK_reusable_rubrics_teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "teachers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reusable_rubric_criteria",
                columns: table => new
                {
                    RubricId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    MaxPoints = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reusable_rubric_criteria", x => new { x.RubricId, x.Position });
                    table.CheckConstraint("ck_reusable_rubric_max_points", "\"MaxPoints\" > 0");
                    table.ForeignKey(
                        name: "FK_reusable_rubric_criteria_reusable_rubrics_RubricId",
                        column: x => x.RubricId,
                        principalTable: "reusable_rubrics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reusable_rubrics_TeacherId",
                table: "reusable_rubrics",
                column: "TeacherId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reusable_rubric_criteria");

            migrationBuilder.DropTable(
                name: "reusable_rubrics");
        }
    }
}
