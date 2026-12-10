using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

public static class TeacherDataServices
{
    public const string ConnectionStringVariable = "SAYSAI_POSTGRES";

    public static IServiceCollection AddTeacherData(this IServiceCollection services, string? connectionString)
    {
        // The desktop can display its setup message before a database is configured.
        services.AddDbContextFactory<TeacherDbContext>(options => options.UseNpgsql(connectionString));
        services.AddSingleton<TeacherSession>();
        services.AddSingleton<IPasswordHasher<TeacherAccount>, PasswordHasher<TeacherAccount>>();
        services.AddTransient<ITeacherAccounts, PostgresTeacherAccounts>();
        services.AddTransient<IClassSections, PostgresClassSections>();
        services.AddTransient<IReusableRubrics, PostgresReusableRubrics>();
        services.AddTransient<IAssessmentDeletion, PostgresAssessmentDeletion>();
        services.AddTransient<IAssessments, PostgresAssessments>();
        services.AddTransient<IAssessmentDetails, PostgresAssessments>();
        services.AddTransient<IAssessmentEvidenceImport, PostgresAssessmentEvidenceImport>();
        services.AddTransient<IAssessmentResultReads, PostgresAssessmentResults>();
        services.AddTransient<IAssessmentResults, PostgresAssessmentResults>();
        services.AddTransient<IClassEnrollments, PostgresClassEnrollments>();
        services.AddTransient<IAssessmentListQueries, PostgresAssessments>();
        services.AddTransient<IAssessmentRosterQueries, PostgresAssessmentResults>();
        services.AddTransient<IAssessmentMaterials, PostgresAssessmentMaterials>();
        return services;
    }

    internal static string RequireConnectionString(string? connectionString) =>
        string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException($"Set {ConnectionStringVariable} to connect to PostgreSQL.")
            : connectionString;
}

public sealed class TeacherDbContextFactory : IDesignTimeDbContextFactory<TeacherDbContext>
{
    public TeacherDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(TeacherDataServices.ConnectionStringVariable);

        var options = new DbContextOptionsBuilder<TeacherDbContext>()
            .UseNpgsql(TeacherDataServices.RequireConnectionString(connectionString))
            .Options;

        return new TeacherDbContext(options);
    }
}
