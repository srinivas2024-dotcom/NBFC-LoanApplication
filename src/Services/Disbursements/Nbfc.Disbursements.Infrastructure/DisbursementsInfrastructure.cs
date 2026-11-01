using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Contracts.Loans;
using Nbfc.Disbursements.Application;
using Nbfc.Disbursements.Domain;
using Polly;
using Polly.Registry;

namespace Nbfc.Disbursements.Infrastructure;

public sealed class DisbursementsDbContext(DbContextOptions<DisbursementsDbContext> options) : ServiceDbContext(options), IDisbursementsDbContext
{
    public DbSet<LoanAccount> LoanAccounts => Set<LoanAccount>();
    public DbSet<Disbursement> Disbursements => Set<Disbursement>();
    public DbSet<RepaymentSchedule> Schedules => Set<RepaymentSchedule>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasSequence<long>("loan_account_number_seq");

        b.Entity<LoanAccount>(e =>
        {
            e.UseXminConcurrency();
            e.HasIndex(a => a.LoanAccountNumber).IsUnique();
            e.HasIndex(a => a.CustomerId);
            e.HasIndex(a => a.ApplicationId).IsUnique().HasFilter("status <> 'Cancelled'").HasDatabaseName("ux_loan_accounts_one_live");
            e.Property(a => a.InterestRateAnnual).IsRate();
            e.HasMany(a => a.Schedules).WithOne().HasForeignKey(s => s.LoanAccountId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Disbursement>(e =>
        {
            e.HasIndex(d => d.IdempotencyKey).IsUnique().HasFilter("status <> 'Failed'");
            e.HasIndex(d => d.ApplicationId);
            e.Property(d => d.Ifsc).HasMaxLength(11);
            e.Property(d => d.BeneficiaryAccountLast4).HasMaxLength(4);
            e.HasOne<LoanAccount>().WithMany().HasForeignKey(d => d.LoanAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(d => d.Attempts).WithOne().HasForeignKey(a => a.DisbursementId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PayoutAttempt>(e => e.HasIndex(a => new { a.DisbursementId, a.AttemptNo }).IsUnique());

        b.Entity<RepaymentSchedule>(e =>
        {
            e.HasIndex(s => new { s.LoanAccountId, s.Version }).IsUnique();
            e.HasIndex(s => s.LoanAccountId).IsUnique().HasFilter("is_current").HasDatabaseName("ux_repayment_schedules_current");
            e.HasMany(s => s.Installments).WithOne().HasForeignKey(i => i.ScheduleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ScheduleInstallment>(e =>
        {
            e.HasIndex(i => new { i.ScheduleId, i.InstallmentNo }).IsUnique();
            e.HasIndex(i => i.DueDate);
        });

        b.AddMessagingTables();
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<DisbursementsDbContext>
{
    public DisbursementsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<DisbursementsDbContext>()
            .UseNpgsql("Host=localhost;Database=disbursement_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}

internal sealed class BeneficiaryDirectoryClient(HttpClient http) : IBeneficiaryDirectory
{
    public async Task<Beneficiary?> GetAsync(Guid customerId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"internal/v1/customers/{customerId}/beneficiary", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Beneficiary>(ct);
    }
}

/// <summary>
/// Bank payout (IMPS/NEFT) stand-in behind the "bank-payout" Polly pipeline. Accounts ending in 999 are
/// rejected permanently ("account closed") to demonstrate saga compensation. Payout:TransientFailureRate
/// (0–1) simulates timeouts that are retried rather than compensated.
/// </summary>
internal sealed class MockPayoutGateway(ResiliencePipelineProvider<string> pipelines, IConfiguration configuration) : IPayoutGateway
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("bank-payout");

    public async Task<PayoutResult> PayAsync(PayoutRequest request, CancellationToken ct) =>
        await _pipeline.ExecuteAsync(async token =>
        {
            await Task.Delay(150, token);
            if (Random.Shared.NextDouble() < configuration.GetValue("Payout:TransientFailureRate", 0d))
                throw new TimeoutException("Bank gateway timed out");

            var reference = $"PO-{request.IdempotencyKey[^12..].ToUpperInvariant()}";
            if (request.AccountNumber.EndsWith("999", StringComparison.Ordinal))
                return new PayoutResult(false, null, "ACCOUNT_CLOSED", "Beneficiary account is closed", reference);

            var utr = $"{(request.Mode == PayoutMode.Imps ? "IMPS" : "NEFT")}{DateTime.UtcNow:yyMMdd}{Random.Shared.NextInt64(100_000_000, 999_999_999)}";
            return new PayoutResult(true, utr, null, null, reference);
        }, ct);
}

public static class DependencyInjection
{
    public static IServiceCollection AddDisbursementsInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<DisbursementsDbContext>(configuration);
        services.AddScoped<IDisbursementsDbContext>(sp => sp.GetRequiredService<DisbursementsDbContext>());
        services.AddPiiProtection(configuration);
        services.AddProviderResilience("bank-payout");
        services.AddScoped<IPayoutGateway, MockPayoutGateway>();
        services.AddInternalServiceClient<IBeneficiaryDirectory, BeneficiaryDirectoryClient>(configuration, "Services:Customers");

        services.AddRabbitMqMessaging<DisbursementsDbContext>(configuration, m => m
            .Handle<InitiateDisbursement, DisbursementService>());
        return services;
    }
}
