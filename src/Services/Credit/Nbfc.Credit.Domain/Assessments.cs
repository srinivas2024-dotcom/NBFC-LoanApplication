using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Credit.Domain;

public enum Bureau { Cibil, Experian, Equifax, Crif }
public enum AssessmentOutcome { Eligible, Refer, Ineligible }
public enum RuleResult { Pass, Refer, Fail }

public sealed class BureauReport : Entity
{
    private BureauReport() { }

    public Guid CustomerId { get; private set; }
    public Guid ApplicationId { get; private set; }
    public Bureau Bureau { get; private set; }
    public string RequestReference { get; private set; } = "";
    public int? Score { get; private set; }
    public int ActiveAccounts { get; private set; }
    public decimal TotalOutstanding { get; private set; }
    public decimal OverdueAmount { get; private set; }
    public int MaxDpd12M { get; private set; }
    public int Enquiries6M { get; private set; }
    public bool HasWriteOff { get; private set; }
    public byte[] RawReportEncrypted { get; private set; } = [];
    public DateTimeOffset PulledAt { get; private set; }
    public DateTimeOffset ValidUntil { get; private set; }

    public static BureauReport Create(Guid customerId, Guid applicationId, Bureau bureau, string reference, int? score, int activeAccounts,
        decimal outstanding, decimal overdue, int maxDpd, int enquiries, bool writeOff, byte[] rawEncrypted, DateTimeOffset now) => new()
    {
        CustomerId = customerId,
        ApplicationId = applicationId,
        Bureau = bureau,
        RequestReference = reference,
        Score = score,
        ActiveAccounts = activeAccounts,
        TotalOutstanding = outstanding,
        OverdueAmount = overdue,
        MaxDpd12M = maxDpd,
        Enquiries6M = enquiries,
        HasWriteOff = writeOff,
        RawReportEncrypted = rawEncrypted,
        PulledAt = now,
        ValidUntil = now.AddDays(30),
    };
}

public sealed record RuleEvaluation(string Rule, RuleResult Result, string Detail);

public sealed record AssessmentInput(
    string ProductCode, decimal RequestedAmount, int TenureMonths, RepaymentType RepaymentType, string EmploymentType,
    decimal MonthlyIncome, decimal MonthlyObligations, int? BusinessVintageMonths, decimal? GoldValuation,
    decimal MinRate, decimal MaxRate, decimal? MaxFoirPct, decimal? MaxLtvPct);

public sealed class CreditAssessment : AuditableEntity
{
    private CreditAssessment() { }

    public Guid ApplicationId { get; private set; }
    public string ApplicationNumber { get; private set; } = "";
    public Guid CustomerId { get; private set; }
    public string ProductCode { get; private set; } = "";
    public Guid BureauReportId { get; private set; }
    public AssessmentOutcome Outcome { get; private set; }
    public int InternalScore { get; private set; }
    public string RiskGrade { get; private set; } = "";
    public decimal RequestedAmount { get; private set; }
    public int TenureMonths { get; private set; }
    public RepaymentType RepaymentType { get; private set; }
    public decimal MonthlyIncome { get; private set; }
    public decimal ExistingEmi { get; private set; }
    public decimal ProposedEmi { get; private set; }
    public decimal? FoirPct { get; private set; }
    public decimal? LtvPct { get; private set; }
    public decimal? GoldValuation { get; private set; }
    public decimal EligibleAmount { get; private set; }
    public decimal RecommendedRate { get; private set; }
    public decimal MinRate { get; private set; }
    public decimal MaxRate { get; private set; }
    public string RuleResults { get; private set; } = "[]";
    public string ScorecardVersion { get; private set; } = Scorecard.Version;
    public DateTimeOffset AssessedAt { get; private set; }

    public string FailedRulesSummary { get; private set; } = "";

    public static CreditAssessment Create(Guid applicationId, string applicationNumber, Guid customerId, AssessmentInput input,
        BureauReport bureau, ScorecardResult result, string ruleResultsJson, DateTimeOffset now) => new()
    {
        ApplicationId = applicationId,
        ApplicationNumber = applicationNumber,
        CustomerId = customerId,
        ProductCode = input.ProductCode,
        BureauReportId = bureau.Id,
        Outcome = result.Outcome,
        InternalScore = result.InternalScore,
        RiskGrade = result.RiskGrade,
        RequestedAmount = input.RequestedAmount,
        TenureMonths = input.TenureMonths,
        RepaymentType = input.RepaymentType,
        MonthlyIncome = input.MonthlyIncome,
        ExistingEmi = input.MonthlyObligations,
        ProposedEmi = result.ProposedEmi,
        FoirPct = result.FoirPct,
        LtvPct = result.LtvPct,
        GoldValuation = input.GoldValuation,
        EligibleAmount = result.EligibleAmount,
        RecommendedRate = result.RecommendedRate,
        MinRate = input.MinRate,
        MaxRate = input.MaxRate,
        RuleResults = ruleResultsJson,
        FailedRulesSummary = string.Join("; ", result.Rules.Where(r => r.Result == RuleResult.Fail).Select(r => r.Detail)),
        AssessedAt = now,
    };
}

public sealed record ScorecardResult(
    AssessmentOutcome Outcome, int InternalScore, string RiskGrade, decimal RecommendedRate, decimal ProposedEmi,
    decimal? FoirPct, decimal? LtvPct, decimal EligibleAmount, IReadOnlyList<RuleEvaluation> Rules);

/// <summary>
/// Policy rules for the three products. Any Fail → Ineligible; any Refer → underwriter judgement; otherwise Eligible.
/// Underwriters always see the result — Eligible and Refer both go to the review queue.
/// </summary>
public static class Scorecard
{
    public const string Version = "2026.1";
    private static readonly string[] Grades = ["A", "B", "C", "D", "E"];

    public static ScorecardResult Evaluate(AssessmentInput input, BureauReport bureau)
    {
        var rules = new List<RuleEvaluation>();
        var isGold = input.GoldValuation is not null || input.MaxLtvPct is not null;
        var isBusiness = input.ProductCode == "BL";

        // Bureau
        if (bureau.Score is null)
            rules.Add(new("BureauScore", isGold ? RuleResult.Pass : RuleResult.Refer, "No bureau history (new to credit)"));
        else if (bureau.Score < (isGold ? 550 : 600))
            rules.Add(new("BureauScore", isGold ? RuleResult.Refer : RuleResult.Fail, $"Bureau score {bureau.Score} below policy minimum"));
        else if (bureau.Score < 700)
            rules.Add(new("BureauScore", RuleResult.Refer, $"Bureau score {bureau.Score} is in the 600–699 band"));
        else
            rules.Add(new("BureauScore", RuleResult.Pass, $"Bureau score {bureau.Score}"));

        rules.Add(bureau.HasWriteOff
            ? new("WriteOff", isGold ? RuleResult.Refer : RuleResult.Fail, "Written-off account in bureau history")
            : new("WriteOff", RuleResult.Pass, "No write-offs"));

        rules.Add(bureau.MaxDpd12M switch
        {
            > 90 => new("Delinquency", isGold ? RuleResult.Refer : RuleResult.Fail, $"{bureau.MaxDpd12M} days past due in last 12 months"),
            > 30 => new("Delinquency", RuleResult.Refer, $"{bureau.MaxDpd12M} days past due in last 12 months"),
            _ => new("Delinquency", RuleResult.Pass, $"Max DPD {bureau.MaxDpd12M} in last 12 months"),
        });

        rules.Add(bureau.Enquiries6M > 6
            ? new("Enquiries", RuleResult.Refer, $"{bureau.Enquiries6M} credit enquiries in 6 months")
            : new("Enquiries", RuleResult.Pass, $"{bureau.Enquiries6M} credit enquiries in 6 months"));

        // Pricing by risk grade
        var internalScore = bureau.Score ?? 680;
        var gradeIndex = internalScore switch { >= 780 => 0, >= 740 => 1, >= 700 => 2, >= 650 => 3, _ => 4 };
        var rate = Math.Round((input.MinRate + gradeIndex * (input.MaxRate - input.MinRate) / 4m) * 4, MidpointRounding.AwayFromZero) / 4;
        var proposedEmi = LoanMath.Schedule(input.RequestedAmount, rate, input.TenureMonths, DateOnly.MinValue, input.RepaymentType)[0].Amount;

        decimal? foir = null, ltv = null;
        var eligible = input.RequestedAmount;

        if (isGold)
        {
            var valuation = input.GoldValuation ?? 0;
            var maxLtv = input.MaxLtvPct ?? 75;
            ltv = valuation > 0 ? Math.Round(input.RequestedAmount / valuation * 100, 2) : null;
            eligible = Math.Floor(valuation * maxLtv / 100 / 100) * 100;
            rules.Add(ltv is null
                ? new("Ltv", RuleResult.Fail, "Gold has not been valued")
                : ltv <= maxLtv
                    ? new("Ltv", RuleResult.Pass, $"LTV {ltv}% within {maxLtv}% cap")
                    : new("Ltv", RuleResult.Fail, $"LTV {ltv}% exceeds the {maxLtv}% RBI cap"));
        }
        else
        {
            var maxFoir = input.MaxFoirPct ?? 50;
            if (input.MonthlyIncome <= 0)
            {
                rules.Add(new("Foir", RuleResult.Fail, "No income declared"));
                eligible = 0;
            }
            else
            {
                foir = Math.Round((input.MonthlyObligations + proposedEmi) / input.MonthlyIncome * 100, 2);
                rules.Add(foir <= maxFoir
                    ? new("Foir", RuleResult.Pass, $"FOIR {foir}% within {maxFoir}%")
                    : foir <= maxFoir + 10
                        ? new("Foir", RuleResult.Refer, $"FOIR {foir}% above {maxFoir}% policy")
                        : new("Foir", RuleResult.Fail, $"FOIR {foir}% far above {maxFoir}% policy"));

                var emiCapacity = input.MonthlyIncome * maxFoir / 100 - input.MonthlyObligations;
                eligible = Math.Min(input.RequestedAmount, Math.Max(0, Math.Floor(PrincipalFor(emiCapacity, rate, input.TenureMonths) / 1000) * 1000));
            }

            if (isBusiness)
            {
                rules.Add(input.BusinessVintageMonths >= 24
                    ? new("BusinessVintage", RuleResult.Pass, $"{input.BusinessVintageMonths} months in business")
                    : new("BusinessVintage", RuleResult.Fail, "Business must be at least 24 months old"));
            }
        }

        if (eligible < input.RequestedAmount && eligible > 0)
            rules.Add(new("EligibleAmount", RuleResult.Refer, $"Eligible for ₹{eligible:N0} against ₹{input.RequestedAmount:N0} requested"));

        var outcome = rules.Any(r => r.Result == RuleResult.Fail) || eligible <= 0 ? AssessmentOutcome.Ineligible
            : rules.Any(r => r.Result == RuleResult.Refer) ? AssessmentOutcome.Refer
            : AssessmentOutcome.Eligible;

        return new ScorecardResult(outcome, internalScore, Grades[gradeIndex], rate, proposedEmi, foir, ltv, eligible, rules);
    }

    public static int GradeRank(string grade) => Array.IndexOf(Grades, grade);

    private static decimal PrincipalFor(decimal emi, decimal annualRate, int months)
    {
        if (emi <= 0) return 0;
        var r = (double)LoanMath.MonthlyRate(annualRate);
        var factor = Math.Pow(1 + r, months);
        return (decimal)((double)emi * (factor - 1) / (r * factor));
    }
}
