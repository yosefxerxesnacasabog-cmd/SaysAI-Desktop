using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaysAI.Teacher.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialTeacherSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "students",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_students", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "teachers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Gmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    TeacherIdNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    MiddleName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teachers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "class_sections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectionName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Subject = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    GradeLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    InviteCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_class_sections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_class_sections_teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "teachers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessments", x => x.Id);
                    table.UniqueConstraint("AK_assessments_Id_ClassSectionId", x => new { x.Id, x.ClassSectionId });
                    table.ForeignKey(
                        name: "FK_assessments_class_sections_ClassSectionId",
                        column: x => x.ClassSectionId,
                        principalTable: "class_sections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "enrollments",
                columns: table => new
                {
                    ClassSectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_enrollments", x => new { x.ClassSectionId, x.StudentId });
                    table.ForeignKey(
                        name: "FK_enrollments_class_sections_ClassSectionId",
                        column: x => x.ClassSectionId,
                        principalTable: "class_sections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_enrollments_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessment_questions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_questions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assessment_questions_assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "learning_materials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_learning_materials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_learning_materials_assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rubric_criteria",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    MaxPoints = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rubric_criteria", x => x.Id);
                    table.UniqueConstraint("AK_rubric_criteria_Id_AssessmentId", x => new { x.Id, x.AssessmentId });
                    table.CheckConstraint("ck_rubric_max_points", "\"MaxPoints\" > 0");
                    table.ForeignKey(
                        name: "FK_rubric_criteria_assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assessment_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassSectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    HasSavedAnswers = table.Column<bool>(type: "boolean", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AiSummary = table.Column<string>(type: "text", nullable: true),
                    AiSuggestedPoints = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_sessions", x => x.Id);
                    table.UniqueConstraint("AK_assessment_sessions_Id_AssessmentId", x => new { x.Id, x.AssessmentId });
                    table.CheckConstraint("ck_session_status", "(\"Status\" = 'InProgress' AND \"SubmittedAt\" IS NULL) OR (\"Status\" = 'Submitted' AND \"SubmittedAt\" >= \"StartedAt\" AND \"SubmittedAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_assessment_sessions_assessments_AssessmentId_ClassSectionId",
                        columns: x => new { x.AssessmentId, x.ClassSectionId },
                        principalTable: "assessments",
                        principalColumns: new[] { "Id", "ClassSectionId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_assessment_sessions_enrollments_ClassSectionId_StudentId",
                        columns: x => new { x.ClassSectionId, x.StudentId },
                        principalTable: "enrollments",
                        principalColumns: new[] { "ClassSectionId", "StudentId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "session_rubric_scores",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CriterionId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    SuggestedPoints = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Evidence = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_rubric_scores", x => new { x.SessionId, x.CriterionId });
                    table.CheckConstraint("ck_rubric_suggested_points", "\"SuggestedPoints\" >= 0");
                    table.ForeignKey(
                        name: "FK_session_rubric_scores_assessment_sessions_SessionId_Assessm~",
                        columns: x => new { x.SessionId, x.AssessmentId },
                        principalTable: "assessment_sessions",
                        principalColumns: new[] { "Id", "AssessmentId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_session_rubric_scores_rubric_criteria_CriterionId_Assessmen~",
                        columns: x => new { x.CriterionId, x.AssessmentId },
                        principalTable: "rubric_criteria",
                        principalColumns: new[] { "Id", "AssessmentId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "teacher_reviews",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    FinalPoints = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Feedback = table.Column<string>(type: "text", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teacher_reviews", x => x.SessionId);
                    table.CheckConstraint("ck_review_final_points", "\"FinalPoints\" >= 0");
                    table.ForeignKey(
                        name: "FK_teacher_reviews_assessment_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "assessment_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_teacher_reviews_teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "teachers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transcript_entries",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Speaker = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transcript_entries", x => new { x.SessionId, x.Position });
                    table.ForeignKey(
                        name: "FK_transcript_entries_assessment_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "assessment_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assessment_questions_AssessmentId_Position",
                table: "assessment_questions",
                columns: new[] { "AssessmentId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_sessions_AssessmentId_ClassSectionId",
                table: "assessment_sessions",
                columns: new[] { "AssessmentId", "ClassSectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_assessment_sessions_AssessmentId_StudentId",
                table: "assessment_sessions",
                columns: new[] { "AssessmentId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_sessions_ClassSectionId_StudentId",
                table: "assessment_sessions",
                columns: new[] { "ClassSectionId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_assessment_sessions_ExternalId",
                table: "assessment_sessions",
                column: "ExternalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assessments_ClassSectionId",
                table: "assessments",
                column: "ClassSectionId");

            migrationBuilder.CreateIndex(
                name: "IX_class_sections_TeacherId",
                table: "class_sections",
                column: "TeacherId");

            migrationBuilder.CreateIndex(
                name: "uq_class_sections_invite_code",
                table: "class_sections",
                column: "InviteCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_StudentId",
                table: "enrollments",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_learning_materials_AssessmentId",
                table: "learning_materials",
                column: "AssessmentId");

            migrationBuilder.CreateIndex(
                name: "IX_rubric_criteria_AssessmentId_Position",
                table: "rubric_criteria",
                columns: new[] { "AssessmentId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_session_rubric_scores_CriterionId_AssessmentId",
                table: "session_rubric_scores",
                columns: new[] { "CriterionId", "AssessmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_session_rubric_scores_SessionId_AssessmentId",
                table: "session_rubric_scores",
                columns: new[] { "SessionId", "AssessmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_students_ExternalId",
                table: "students",
                column: "ExternalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_teacher_reviews_TeacherId",
                table: "teacher_reviews",
                column: "TeacherId");

            migrationBuilder.CreateIndex(
                name: "uq_teachers_gmail",
                table: "teachers",
                column: "Gmail",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_teachers_number",
                table: "teachers",
                column: "TeacherIdNumber",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assessment_questions");

            migrationBuilder.DropTable(
                name: "learning_materials");

            migrationBuilder.DropTable(
                name: "session_rubric_scores");

            migrationBuilder.DropTable(
                name: "teacher_reviews");

            migrationBuilder.DropTable(
                name: "transcript_entries");

            migrationBuilder.DropTable(
                name: "rubric_criteria");

            migrationBuilder.DropTable(
                name: "assessment_sessions");

            migrationBuilder.DropTable(
                name: "assessments");

            migrationBuilder.DropTable(
                name: "enrollments");

            migrationBuilder.DropTable(
                name: "class_sections");

            migrationBuilder.DropTable(
                name: "students");

            migrationBuilder.DropTable(
                name: "teachers");
        }
    }
}
