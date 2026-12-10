using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaysAI.Teacher.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherCriterionScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CriterionScoresJson",
                table: "teacher_reviews",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CriterionScoresJson",
                table: "teacher_reviews");
        }
    }
}
