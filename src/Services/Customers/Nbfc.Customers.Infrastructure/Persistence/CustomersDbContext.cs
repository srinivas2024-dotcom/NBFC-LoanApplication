using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Customers.Application;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Infrastructure.Persistence;

public sealed class CustomersDbContext(DbContextOptions<CustomersDbContext> options) : ServiceDbContext(options), ICustomersDbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<KycCase> KycCases => Set<KycCase>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasSequence<long>("customer_number_seq");

        b.Entity<Customer>(e =>
        {
            e.UseXminConcurrency();
            e.HasIndex(c => c.CustomerNumber).IsUnique();
            e.HasIndex(c => c.Mobile).IsUnique();
            e.HasIndex(c => c.PanHash).IsUnique().HasFilter("pan_hash IS NOT NULL");
            e.HasIndex(c => c.KycStatus);
            e.Property(c => c.CustomerNumber).HasMaxLength(20);
            e.Property(c => c.Mobile).HasMaxLength(10);
            e.Property(c => c.PanLast4).HasMaxLength(4);
            e.Property(c => c.AadhaarLast4).HasMaxLength(4);
            e.Ignore(c => c.FullName);
            e.Ignore(c => c.KycDetailsSubmitted);
            e.Ignore(c => c.ProfileComplete);
            e.Ignore(c => c.PrimaryVerifiedAccount);
            e.HasMany(c => c.Addresses).WithOne().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.BankAccounts).WithOne().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(c => c.Consents).WithOne().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Address>(e =>
        {
            e.Property(a => a.StateCode).HasMaxLength(3);
            e.Property(a => a.Pincode).HasMaxLength(6);
        });

        b.Entity<BankAccount>(e =>
        {
            e.HasIndex(a => new { a.CustomerId, a.AccountNumberHash }).IsUnique();
            e.HasIndex(a => a.CustomerId).IsUnique().HasFilter("is_primary").HasDatabaseName("ux_bank_accounts_one_primary");
            e.Property(a => a.Ifsc).HasMaxLength(11);
            e.Property(a => a.AccountLast4).HasMaxLength(4);
            e.Property(a => a.NameMatchScore).IsRate();
        });

        b.Entity<KycCase>(e =>
        {
            e.UseXminConcurrency();
            e.HasIndex(k => k.Status);
            e.HasIndex(k => k.CustomerId).IsUnique()
                .HasFilter("status IN ('Pending','ManualReview')").HasDatabaseName("ux_kyc_cases_one_open");
            e.Property(k => k.DecisionReason).IsLongText();
            e.HasMany(k => k.Checks).WithOne().HasForeignKey(c => c.KycCaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Customer>().WithMany().HasForeignKey(k => k.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<KycCheck>(e => e.Property(c => c.Score).IsRate());

        b.AddMessagingTables();
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<CustomersDbContext>
{
    public CustomersDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CustomersDbContext>()
            .UseNpgsql("Host=localhost;Database=customer_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}
