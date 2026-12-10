using Microsoft.EntityFrameworkCore;

namespace SaysAI.Teacher.Data;

public sealed class TeacherDbContext(DbContextOptions<TeacherDbContext> options) : DbContext(options)
{
    public DbSet<TeacherAccount> Teachers => Set<TeacherAccount>();
    public DbSet<ClassSection> ClassSections => Set<ClassSection>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<ReusableRubric> ReusableRubrics => Set<ReusableRubric>();
    public DbSet<RubricCriterion> RubricCriteria => Set<RubricCriterion>();
    public DbSet<AssessmentQuestion> AssessmentQuestions => Set<AssessmentQuestion>();
    public DbSet<LearningMaterial> LearningMaterials => Set<LearningMaterial>();
    public DbSet<AssessmentSession> AssessmentSessions => Set<AssessmentSession>();
    public DbSet<TranscriptEntry> TranscriptEntries => Set<TranscriptEntry>();
    public DbSet<SessionRubricScore> SessionRubricScores => Set<SessionRubricScore>();
    public DbSet<TeacherReview> TeacherReviews => Set<TeacherReview>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<TeacherAccount>(teacher =>
        {
            teacher.ToTable("teachers");
            teacher.Property(x => x.Gmail).HasMaxLength(254);
            teacher.Property(x => x.TeacherIdNumber).HasMaxLength(64);
            teacher.Property(x => x.FirstName).HasMaxLength(100);
            teacher.Property(x => x.MiddleName).HasMaxLength(100);
            teacher.Property(x => x.LastName).HasMaxLength(100);
            teacher.HasIndex(x => x.Gmail).IsUnique().HasDatabaseName("uq_teachers_gmail");
            teacher.HasIndex(x => x.TeacherIdNumber).IsUnique().HasDatabaseName("uq_teachers_number");
        });

        model.Entity<ClassSection>(section =>
        {
            section.ToTable("class_sections");
            section.Property(x => x.SectionName).HasMaxLength(100);
            section.Property(x => x.Subject).HasMaxLength(100);
            section.Property(x => x.GradeLevel).HasMaxLength(32);
            section.Property(x => x.InviteCode).HasMaxLength(16);
            section.HasIndex(x => x.InviteCode).IsUnique().HasDatabaseName("uq_class_sections_invite_code");
            section.HasOne<TeacherAccount>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Student>(student =>
        {
            student.ToTable("students");
            student.Property(x => x.ExternalId).HasMaxLength(120);
            student.Property(x => x.Name).HasMaxLength(160);
            student.HasIndex(x => x.ExternalId).IsUnique();
        });

        model.Entity<Enrollment>(enrollment =>
        {
            enrollment.ToTable("enrollments");
            enrollment.HasKey(x => new { x.ClassSectionId, x.StudentId });
            enrollment.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.ClassSectionId).OnDelete(DeleteBehavior.Restrict);
            enrollment.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Assessment>(assessment =>
        {
            assessment.ToTable("assessments");
            assessment.HasAlternateKey(x => new { x.Id, x.ClassSectionId });
            assessment.Property(x => x.Title).HasMaxLength(160);
            assessment.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.ClassSectionId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<ReusableRubric>(rubric =>
        {
            rubric.ToTable("reusable_rubrics");
            rubric.Property(x => x.Title).HasMaxLength(160);
            rubric.HasOne<TeacherAccount>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            rubric.HasMany(x => x.Criteria).WithOne().HasForeignKey(x => x.RubricId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ReusableRubricCriterion>(criterion =>
        {
            criterion.ToTable("reusable_rubric_criteria", rules => rules.HasCheckConstraint(
                "ck_reusable_rubric_max_points", "\"MaxPoints\" > 0"));
            criterion.HasKey(x => new { x.RubricId, x.Position });
            criterion.Property(x => x.Name).HasMaxLength(120);
            criterion.Property(x => x.MaxPoints).HasPrecision(10, 2);
        });

        model.Entity<RubricCriterion>(criterion =>
        {
            criterion.ToTable("rubric_criteria", rules => rules.HasCheckConstraint("ck_rubric_max_points", "\"MaxPoints\" > 0"));
            criterion.HasAlternateKey(x => new { x.Id, x.AssessmentId });
            criterion.Property(x => x.Name).HasMaxLength(120);
            criterion.Property(x => x.MaxPoints).HasPrecision(10, 2);
            criterion.HasIndex(x => new { x.AssessmentId, x.Position }).IsUnique();
            criterion.HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<AssessmentQuestion>(question =>
        {
            question.ToTable("assessment_questions");
            question.HasIndex(x => new { x.AssessmentId, x.Position }).IsUnique();
            question.HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<LearningMaterial>(material =>
        {
            material.ToTable("learning_materials");
            material.Property(x => x.FileName).HasMaxLength(255);
            material.Property(x => x.ContentType).HasMaxLength(120);
            material.HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<AssessmentSession>(session =>
        {
            session.ToTable("assessment_sessions", rules => rules.HasCheckConstraint(
                "ck_session_status",
                "(\"Status\" = 'InProgress' AND \"SubmittedAt\" IS NULL) OR " +
                "(\"Status\" = 'Submitted' AND \"SubmittedAt\" >= \"StartedAt\" AND \"SubmittedAt\" IS NOT NULL)"));
            session.HasAlternateKey(x => new { x.Id, x.AssessmentId });
            session.Property(x => x.ExternalId).HasMaxLength(120);
            session.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            session.Property(x => x.AiSuggestedPoints).HasPrecision(10, 2);
            session.HasIndex(x => x.ExternalId).IsUnique();
            session.HasIndex(x => new { x.AssessmentId, x.StudentId }).IsUnique();
            session.HasOne<Assessment>().WithMany()
                .HasForeignKey(x => new { x.AssessmentId, x.ClassSectionId })
                .HasPrincipalKey(x => new { x.Id, x.ClassSectionId })
                .OnDelete(DeleteBehavior.Cascade);
            session.HasOne<Enrollment>().WithMany()
                .HasForeignKey(x => new { x.ClassSectionId, x.StudentId }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<TranscriptEntry>(entry =>
        {
            entry.ToTable("transcript_entries");
            entry.HasKey(x => new { x.SessionId, x.Position });
            entry.Property(x => x.Speaker).HasConversion<string>().HasMaxLength(16);
            entry.HasOne<AssessmentSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SessionRubricScore>(score =>
        {
            score.ToTable("session_rubric_scores", rules => rules.HasCheckConstraint(
                "ck_rubric_suggested_points", "\"SuggestedPoints\" >= 0"));
            score.HasKey(x => new { x.SessionId, x.CriterionId });
            score.Property(x => x.SuggestedPoints).HasPrecision(10, 2);
            score.HasOne<AssessmentSession>().WithMany()
                .HasForeignKey(x => new { x.SessionId, x.AssessmentId })
                .HasPrincipalKey(x => new { x.Id, x.AssessmentId })
                .OnDelete(DeleteBehavior.Cascade);
            score.HasOne<RubricCriterion>().WithMany()
                .HasForeignKey(x => new { x.CriterionId, x.AssessmentId })
                .HasPrincipalKey(x => new { x.Id, x.AssessmentId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<TeacherReview>(review =>
        {
            review.ToTable("teacher_reviews", rules => rules.HasCheckConstraint("ck_review_final_points", "\"FinalPoints\" >= 0"));
            review.HasKey(x => x.SessionId);
            review.Property(x => x.FinalPoints).HasPrecision(10, 2);
            review.Property(x => x.CriterionScoresJson).HasColumnType("jsonb");
            review.HasOne<AssessmentSession>().WithOne().HasForeignKey<TeacherReview>(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            review.HasOne<TeacherAccount>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
