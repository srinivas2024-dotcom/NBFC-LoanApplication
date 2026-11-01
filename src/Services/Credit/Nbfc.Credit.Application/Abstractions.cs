using Microsoft.EntityFrameworkCore;
using Nbfc.Credit.Domain;

namespace Nbfc.Credit.Application;

public interface ICreditDbContext
{
    DbSet<BureauReport> BureauReports { get; }
    DbSet<CreditAssessment> Assessments { get; }
    DbSet<ReviewTask> ReviewTasks { get; }
    DbSet<UnderwritingDecision> Decisions { get; }
    DbSet<AuthorityLimit> AuthorityLimits { get; }
    DbSet<CustomerExposure> Exposures { get; }
    DbSet<ExposureEntry> ExposureEntries { get; }
    DbSet<ApplicationDocumentCheck> DocumentChecks { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public sealed record BureauPull(
    Bureau Bureau, string Reference, int? Score, int ActiveAccounts, decimal TotalOutstanding, decimal OverdueAmount,
    int MaxDpd12M, int Enquiries6M, bool HasWriteOff, string RawReportJson);

/// <summary>Credit bureau adapter (CIBIL / Experian / Equifax / CRIF) — mocked locally.</summary>
public interface IBureauClient
{
    Task<BureauPull> PullAsync(Guid customerId, Guid applicationId, CancellationToken ct);
}
