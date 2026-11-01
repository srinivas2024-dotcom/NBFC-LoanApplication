using Microsoft.EntityFrameworkCore;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application;

public interface ILoansDbContext
{
    DbSet<LoanProduct> Products { get; }
    DbSet<LoanApplication> Applications { get; }
    DbSet<Sanction> Sanctions { get; }
    DbSet<LoanSagaState> SagaStates { get; }
    DbSet<SagaTimeout> SagaTimeouts { get; }
    DbSet<ApplicationDocument> Documents { get; }
    DbSet<DocumentContent> DocumentContents { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public sealed record CustomerSummary(
    Guid CustomerId, string CustomerNumber, string FullName, string KycStatus, bool KycValid, bool KycDetailsSubmitted,
    bool ProfileComplete, bool HasVerifiedBankAccount, string? OccupationType);

/// <summary>Port for the synchronous Customers lookup (typed HttpClient + Polly in Infrastructure).</summary>
public interface ICustomerDirectory
{
    Task<CustomerSummary?> GetSummaryAsync(Guid customerId, CancellationToken ct);
}

public sealed class LoanSagaOptions
{
    /// <summary>How long a sanction stays open for the customer to accept.</summary>
    public int SanctionValidityDays { get; set; } = 30;
}
