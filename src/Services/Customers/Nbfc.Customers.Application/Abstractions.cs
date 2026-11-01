using Microsoft.EntityFrameworkCore;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Application;

public interface ICustomersDbContext
{
    DbSet<Customer> Customers { get; }
    DbSet<BankAccount> BankAccounts { get; }
    DbSet<KycCase> KycCases { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>PAN / Aadhaar / CKYC verification provider (NSDL/Protean, UIDAI OKYC, CERSAI) — mocked locally.</summary>
public interface IKycProvider
{
    Task<CheckOutcome> VerifyPanAsync(string pan, string fullName, DateOnly dateOfBirth, CancellationToken ct);
    Task<CheckOutcome> VerifyAadhaarAsync(string vaultReference, string fullName, CancellationToken ct);
    Task<CheckOutcome> SearchCkycAsync(string pan, CancellationToken ct);
}

/// <summary>Aadhaar Data Vault: the number goes in, only a reference token comes back (UIDAI rules).</summary>
public interface IAadhaarVault
{
    Task<string> StoreAsync(string aadhaarNumber, CancellationToken ct);
}

public sealed record PennyDropResult(bool Success, string? NameAtBank, string Reference, string? FailureReason);

public interface IPennyDropProvider
{
    /// <param name="declaredHolderName">Name the customer entered; real banks ignore it, the mock echoes it back.</param>
    Task<PennyDropResult> VerifyAsync(string accountNumber, string ifsc, string declaredHolderName, CancellationToken ct);
}
