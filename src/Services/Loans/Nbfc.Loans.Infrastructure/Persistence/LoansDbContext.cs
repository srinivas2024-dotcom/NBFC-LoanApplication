using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Loans.Application;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Infrastructure.Persistence;

public sealed class LoansDbContext(DbContextOptions<LoansDbContext> options) : ServiceDbContext(options), ILoansDbContext
{
    public DbSet<LoanProduct> Products => Set<LoanProduct>();
    public DbSet<LoanApplication> Applications => Set<LoanApplication>();
    public DbSet<Sanction> Sanctions => Set<Sanction>();
    public DbSet<LoanSagaState> SagaStates => Set<LoanSagaState>();
    public DbSet<SagaTimeout> SagaTimeouts => Set<SagaTimeout>();
    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();
    public DbSet<DocumentContent> DocumentContents => Set<DocumentContent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasSequence<long>("application_number_seq");
        b.HasSequence<long>("sanction_number_seq");
        b.HasSequence<long>("gold_packet_seq");

        b.Entity<LoanProduct>(e =>
        {
            e.ToTable("loan_products");
            e.HasIndex(p => p.Code).IsUnique();
            e.Property(p => p.Code).HasMaxLength(10);
            e.Property(p => p.MinRateAnnual).IsRate();
            e.Property(p => p.MaxRateAnnual).IsRate();
            e.Property(p => p.ProcessingFeePct).IsRate();
            e.Property(p => p.MaxFoirPct).IsRate();
            e.Property(p => p.MaxLtvPct).IsRate();
            e.Ignore(p => p.AllowedRepaymentTypes);
        });

        b.Entity<LoanApplication>(e =>
        {
            e.ToTable("loan_applications");
            e.UseXminConcurrency();
            e.HasIndex(a => a.ApplicationNumber).IsUnique();
            e.HasIndex(a => new { a.CustomerId, a.CreatedAt });
            e.HasIndex(a => a.Status);
            e.Property(a => a.ApplicationNumber).HasMaxLength(20);
            e.Ignore(a => a.IsClosed);
            e.HasOne<LoanProduct>().WithMany().HasForeignKey(a => a.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.OwnsOne(a => a.Applicant, o =>
            {
                o.ToTable("applicant_details");
                o.WithOwner().HasForeignKey("ApplicationId");
                o.Property(x => x.Gstin).HasMaxLength(15);
            });
            e.HasOne(a => a.GoldPledge).WithOne().HasForeignKey<GoldPledge>(g => g.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(a => a.History).WithOne().HasForeignKey(h => h.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_loan_applications_amount", "requested_amount > 0 AND tenure_months > 0"));
        });

        b.Entity<ApplicationStatusHistory>(e =>
        {
            e.ToTable("application_status_history");
            e.Property(h => h.Reason).IsLongText();
            e.Property(h => h.ChangedBy).HasMaxLength(64);
        });

        b.Entity<GoldPledge>(e =>
        {
            e.HasIndex(g => g.PacketNumber).IsUnique().HasFilter("packet_number IS NOT NULL");
            e.Property(g => g.TotalGrossWeightGrams).IsWeight();
            e.Property(g => g.TotalNetWeightGrams).IsWeight();
            e.HasMany(g => g.Items).WithOne().HasForeignKey(i => i.PledgeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GoldItem>(e =>
        {
            e.Property(i => i.GrossWeightGrams).IsWeight();
            e.Property(i => i.NetWeightGrams).IsWeight();
            e.Property(i => i.PurityKarat).HasPrecision(4, 1);
        });

        b.Entity<Sanction>(e =>
        {
            e.HasIndex(s => s.SanctionNumber).IsUnique();
            e.HasIndex(s => s.ApplicationId).IsUnique()
                .HasFilter("status IN ('Issued','Accepted')").HasDatabaseName("ux_sanctions_one_live");
            e.Property(s => s.InterestRateAnnual).IsRate();
            e.Property(s => s.Apr).IsRate();
            e.Property(s => s.Conditions).IsLongText();
            e.HasOne<LoanApplication>().WithMany().HasForeignKey(s => s.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LoanSagaState>(e =>
        {
            e.ToTable("loan_saga_state");
            e.HasKey(s => s.CorrelationId);
            e.UseXminConcurrency();
            e.Ignore(s => s.IsFinal);
            e.Property(s => s.FailureReason).IsLongText();
            e.HasOne<LoanApplication>().WithOne().HasForeignKey<LoanSagaState>(s => s.CorrelationId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SagaTimeout>(e =>
        {
            e.HasIndex(t => t.DueAt).HasFilter("fired_at IS NULL AND cancelled_at IS NULL").HasDatabaseName("ix_saga_timeouts_due");
            e.HasOne<LoanSagaState>().WithMany().HasForeignKey(t => t.CorrelationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApplicationDocument>(e =>
        {
            e.ToTable("application_documents");
            e.UseXminConcurrency();
            e.HasIndex(d => new { d.ApplicationId, d.DocumentType, d.Status });
            e.Property(d => d.FileName).HasMaxLength(200);
            e.Property(d => d.ContentType).HasMaxLength(100);
            e.Property(d => d.Sha256).HasMaxLength(64);
            e.Property(d => d.RejectionReason).IsLongText();
            e.Ignore(d => d.IsCurrent);
            e.HasOne<LoanApplication>().WithMany().HasForeignKey(d => d.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DocumentContent>(e =>
        {
            e.ToTable("document_contents");
            e.HasOne<ApplicationDocument>().WithOne().HasForeignKey<DocumentContent>(c => c.Id).OnDelete(DeleteBehavior.Cascade);
        });

        b.AddMessagingTables();
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<LoansDbContext>
{
    public LoansDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<LoansDbContext>()
            .UseNpgsql("Host=localhost;Database=loan_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}
