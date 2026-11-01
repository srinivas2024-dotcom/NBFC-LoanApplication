using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application;

public sealed record ProductDto(
    Guid Id, string Code, string Name, string ProductType, bool IsSecured, decimal MinAmount, decimal MaxAmount,
    int MinTenureMonths, int MaxTenureMonths, decimal MinRateAnnual, decimal MaxRateAnnual, decimal ProcessingFeePct,
    decimal ProcessingFeeMin, decimal? MaxFoirPct, decimal? MaxLtvPct, IReadOnlyList<string> RepaymentTypes, bool IsActive)
{
    public static ProductDto From(LoanProduct p) => new(p.Id, p.Code, p.Name, p.ProductType.ToString(), p.IsSecured, p.MinAmount, p.MaxAmount,
        p.MinTenureMonths, p.MaxTenureMonths, p.MinRateAnnual, p.MaxRateAnnual, p.ProcessingFeePct, p.ProcessingFeeMin, p.MaxFoirPct,
        p.MaxLtvPct, p.AllowedRepaymentTypes.Select(r => r.ToString()).ToList(), p.IsActive);
}

public sealed record ApplicationSummaryDto(
    Guid Id, string ApplicationNumber, Guid CustomerId, string ProductCode, string ProductType, decimal RequestedAmount,
    int TenureMonths, string RepaymentType, string Status, string? StatusReason, string? RiskGrade,
    DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt);

public sealed record ApplicantDto(
    string EmploymentType, string? EmployerName, string? BusinessName, int? BusinessVintageMonths, string? Gstin,
    decimal MonthlyIncome, decimal MonthlyObligations, decimal? AnnualTurnover, string ResidenceType, int YearsAtResidence);

public sealed record GoldItemDto(string ItemType, int Quantity, decimal GrossWeightGrams, decimal NetWeightGrams, decimal PurityKarat, decimal ItemValue);

public sealed record GoldPledgeDto(
    string Status, string? PacketNumber, decimal TotalGrossWeightGrams, decimal TotalNetWeightGrams, decimal? RatePerGram22K,
    decimal? ValuationAmount, DateTimeOffset? ValuedAt, string? BranchCode, IReadOnlyList<GoldItemDto> Items);

public sealed record SanctionDto(
    Guid Id, string SanctionNumber, decimal SanctionedAmount, decimal InterestRateAnnual, int TenureMonths, string RepaymentType,
    decimal InstallmentAmount, decimal ProcessingFee, decimal GstOnFee, decimal NetDisbursalAmount, decimal Apr,
    decimal TotalInterest, decimal TotalRepayable, string? Conditions, string Status, DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt, DateTimeOffset? CoolingOffEndsAt, string? DeclineOrRevokeReason)
{
    public static SanctionDto From(Sanction s) => new(s.Id, s.SanctionNumber, s.SanctionedAmount, s.InterestRateAnnual, s.TenureMonths,
        s.RepaymentType.ToString(), s.InstallmentAmount, s.ProcessingFee, s.GstOnFee, s.NetDisbursalAmount, s.Apr, s.TotalInterest,
        s.TotalRepayable, s.Conditions, s.Status.ToString(), s.IssuedAt, s.ExpiresAt, s.AcceptedAt, s.CoolingOffEndsAt, s.DeclineOrRevokeReason);
}

public sealed record StatusHistoryDto(string? FromStatus, string ToStatus, string? Reason, string ChangedBy, DateTimeOffset ChangedAt);

public sealed record ApplicationDetailDto(
    ApplicationSummaryDto Summary, string Purpose, decimal? EligibleAmount, ApplicantDto Applicant, GoldPledgeDto? Gold,
    SanctionDto? Sanction, string? WorkflowState, IReadOnlyList<StatusHistoryDto> History);

public sealed record DashboardDto(
    int TotalApplications,
    IReadOnlyDictionary<string, int> ByStatus,
    IReadOnlyDictionary<string, int> ByProduct,
    decimal TotalRequested,
    decimal TotalSanctioned,
    decimal TotalDisbursed,
    decimal ApprovalRatePct);

internal static class Map
{
    public static ApplicationSummaryDto Summary(LoanApplication a) => new(a.Id, a.ApplicationNumber, a.CustomerId, a.ProductCode,
        a.ProductType.ToString(), a.RequestedAmount, a.TenureMonths, a.RepaymentType.ToString(), a.Status.ToString(), a.StatusReason,
        a.RiskGrade, a.CreatedAt, a.SubmittedAt);

    public static ApplicantDto Applicant(ApplicantDetails d) => new(d.EmploymentType.ToString(), d.EmployerName, d.BusinessName,
        d.BusinessVintageMonths, d.Gstin, d.MonthlyIncome, d.MonthlyObligations, d.AnnualTurnover, d.ResidenceType.ToString(), d.YearsAtResidence);

    public static GoldPledgeDto Gold(GoldPledge g) => new(g.Status.ToString(), g.PacketNumber, g.TotalGrossWeightGrams, g.TotalNetWeightGrams,
        g.RatePerGram22K, g.ValuationAmount, g.ValuedAt, g.BranchCode,
        g.Items.Select(i => new GoldItemDto(i.ItemType.ToString(), i.Quantity, i.GrossWeightGrams, i.NetWeightGrams, i.PurityKarat, i.ItemValue)).ToList());
}
