using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Loans;
using Nbfc.Credit.Application;
using Nbfc.Credit.Domain;
using Polly;
using Polly.Registry;

namespace Nbfc.Credit.Infrastructure;

public sealed class CreditDbContext(DbContextOptions<CreditDbContext> options) : ServiceDbContext(options), ICreditDbContext
{
    public DbSet<BureauReport> BureauReports => Set<BureauReport>();
    public DbSet<CreditAssessment> Assessments => Set<CreditAssessment>();
    public DbSet<ReviewTask> ReviewTasks => Set<ReviewTask>();
    public DbSet<UnderwritingDecision> Decisions => Set<UnderwritingDecision>();
    public DbSet<AuthorityLimit> AuthorityLimits => Set<AuthorityLimit>();
    public DbSet<CustomerExposure> Exposures => Set<CustomerExposure>();
    public DbSet<ExposureEntry> ExposureEntries => Set<ExposureEntry>();
    public DbSet<ApplicationDocumentCheck> DocumentChecks => Set<ApplicationDocumentCheck>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<BureauReport>(e =>
        {
            e.HasIndex(r => new { r.CustomerId, r.PulledAt });
            e.Property(r => r.MaxDpd12M).HasColumnName("max_dpd_12m");
            e.Property(r => r.Enquiries6M).HasColumnName("enquiries_6m");
        });

        b.Entity<CreditAssessment>(e =>
        {
            e.ToTable("credit_assessments");
            e.HasIndex(a => a.ApplicationId).IsUnique();
            e.Property(a => a.RuleResults).IsJson();
            e.Property(a => a.FailedRulesSummary).IsLongText();
            e.Property(a => a.FoirPct).IsRate();
            e.Property(a => a.LtvPct).IsRate();
            e.Property(a => a.RecommendedRate).IsRate();
            e.Property(a => a.MinRate).IsRate();
            e.Property(a => a.MaxRate).IsRate();
            e.Property(a => a.RiskGrade).HasMaxLength(1);
            e.HasOne<BureauReport>().WithMany().HasForeignKey(a => a.BureauReportId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ReviewTask>(e =>
        {
            e.UseXminConcurrency();
            e.HasIndex(t => new { t.Stage, t.Status, t.Priority, t.CreatedAt });
            e.HasIndex(t => new { t.ApplicationId, t.Stage }).IsUnique()
                .HasFilter("status IN ('Open','Claimed')").HasDatabaseName("ux_review_tasks_one_open");
            e.HasOne<CreditAssessment>().WithMany().HasForeignKey(t => t.AssessmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<UnderwritingDecision>(e =>
        {
            e.HasIndex(d => d.ApplicationId);
            e.Property(d => d.ApprovedRate).IsRate();
            e.Property(d => d.Remarks).IsLongText();
            e.Property(d => d.Conditions).IsLongText();
            e.HasOne<ReviewTask>().WithMany().HasForeignKey(d => d.ReviewTaskId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuthorityLimit>(e =>
        {
            e.ToTable("authority_matrix");
            e.HasIndex(l => new { l.Role, l.ProductCode }).IsUnique();
        });

        b.Entity<CustomerExposure>(e =>
        {
            e.HasKey(x => x.CustomerId);
            e.UseXminConcurrency();
            e.Ignore(x => x.Available);
            e.ToTable(t => t.HasCheckConstraint("ck_customer_exposures_non_negative", "reserved_amount >= 0 AND utilised_amount >= 0"));
        });

        b.Entity<ExposureEntry>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.EntryType }).IsUnique();
            e.HasOne<CustomerExposure>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ApplicationDocumentCheck>(e =>
        {
            e.ToTable("application_document_checks");
            e.HasKey(x => x.ApplicationId);
        });

        b.AddMessagingTables();
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<CreditDbContext>
{
    public CreditDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CreditDbContext>()
            .UseNpgsql("Host=localhost;Database=credit_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}

/// <summary>
/// Deterministic bureau stand-in, called through the "bureau" Polly pipeline. The score is derived from the
/// customer id (640–829), or forced with Bureau:ForceScore (0 = no hit) to demo reject/refer paths.
/// </summary>
internal sealed class MockBureauClient(ResiliencePipelineProvider<string> pipelines, IConfiguration configuration) : IBureauClient
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("bureau");

    public async Task<BureauPull> PullAsync(Guid customerId, Guid applicationId, CancellationToken ct) =>
        await _pipeline.ExecuteAsync(async token =>
        {
            await Task.Delay(100, token);
            var seed = BitConverter.ToUInt32(customerId.ToByteArray(), 12);
            int? score = configuration.GetValue<int?>("Bureau:ForceScore") switch
            {
                0 => null,
                { } forced => forced,
                null => 640 + (int)(seed % 190),
            };
            var accounts = (int)(seed % 5);
            var pull = new BureauPull(
                Bureau.Cibil,
                $"CIBIL-{applicationId.ToString("N")[..12].ToUpperInvariant()}",
                score,
                accounts,
                accounts * 85_000m,
                score < 650 ? 12_000m : 0m,
                score < 650 ? 45 : 0,
                (int)(seed % 4),
                false,
                "");
            return pull with { RawReportJson = JsonSerializer.Serialize(pull) };
        }, ct);
}

public static class CreditSeeder
{
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<CreditDbContext>();
        if (await db.AuthorityLimits.AnyAsync()) return;
        db.AuthorityLimits.AddRange(
            AuthorityLimit.Create(Roles.CreditManager, "PL", 2_500_000, "D"),
            AuthorityLimit.Create(Roles.CreditManager, "BL", 5_000_000, "D"),
            AuthorityLimit.Create(Roles.CreditManager, "GL", 2_500_000, "E"));
        await db.SaveChangesAsync();
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddCreditInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<CreditDbContext>(configuration);
        services.AddScoped<ICreditDbContext>(sp => sp.GetRequiredService<CreditDbContext>());
        services.AddPiiProtection(configuration);
        services.AddProviderResilience("bureau");
        services.AddScoped<IBureauClient, MockBureauClient>();

        services.AddRabbitMqMessaging<CreditDbContext>(configuration, m => m
            .Handle<RunCreditAssessment, AssessmentService>()
            .Handle<ReleaseExposure, ExposureHandlers>()
            .Handle<DisbursementCompleted, ExposureHandlers>()
            .Handle<ApplicationDocumentsReviewed, DocumentCheckHandler>());
        return services;
    }
}
