using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Credit;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Loans;
using Nbfc.Credit.Domain;

namespace Nbfc.Credit.Application;

public sealed record AssessmentDto(
    Guid Id, Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string ProductCode, string Outcome, int InternalScore,
    string RiskGrade, decimal RequestedAmount, int TenureMonths, decimal MonthlyIncome, decimal ExistingEmi, decimal ProposedEmi,
    decimal? FoirPct, decimal? LtvPct, decimal? GoldValuation, decimal EligibleAmount, decimal RecommendedRate, decimal MinRate,
    decimal MaxRate, IReadOnlyList<RuleEvaluation> Rules, BureauSummaryDto Bureau, string ScorecardVersion, DateTimeOffset AssessedAt);

public sealed record BureauSummaryDto(string Bureau, int? Score, int ActiveAccounts, decimal TotalOutstanding, decimal OverdueAmount,
    int MaxDpd12M, int Enquiries6M, bool HasWriteOff, DateTimeOffset PulledAt);

/// <summary>
/// What the applicant may see about their own credit check: bureau score, outcome and the eligibility rules with
/// their results. Internal scorecard details (internal score, rate band, scorecard version) stay staff-only.
/// </summary>
public sealed record CustomerCreditCheckDto(
    Guid ApplicationId, string Bureau, int? BureauScore, DateTimeOffset BureauPulledAt, int ActiveAccounts, int Enquiries6M,
    string Outcome, string RiskGrade, decimal EligibleAmount, decimal? FoirPct, decimal? LtvPct, IReadOnlyList<RuleEvaluation> Rules,
    DateTimeOffset AssessedAt);

/// <summary>Handles RunCreditAssessment: bureau pull (reused for 30 days), scorecard, review-queue entry.</summary>
public sealed class AssessmentService(ICreditDbContext db, IBureauClient bureau, IPiiProtector pii, IMessagePublisher bus, TimeProvider clock)
    : IMessageHandler<RunCreditAssessment>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public async Task HandleAsync(RunCreditAssessment m, MessageContext context, CancellationToken ct)
    {
        if (await db.Assessments.AnyAsync(a => a.ApplicationId == m.ApplicationId, ct)) return;
        var now = clock.GetUtcNow();

        var report = await db.BureauReports.Where(r => r.CustomerId == m.CustomerId && r.ValidUntil > now)
            .OrderByDescending(r => r.PulledAt).FirstOrDefaultAsync(ct);
        if (report is null)
        {
            var pull = await bureau.PullAsync(m.CustomerId, m.ApplicationId, ct);
            report = BureauReport.Create(m.CustomerId, m.ApplicationId, pull.Bureau, pull.Reference, pull.Score, pull.ActiveAccounts,
                pull.TotalOutstanding, pull.OverdueAmount, pull.MaxDpd12M, pull.Enquiries6M, pull.HasWriteOff, pii.Encrypt(pull.RawReportJson), now);
            db.BureauReports.Add(report);
        }

        var input = new AssessmentInput(m.ProductCode, m.RequestedAmount, m.TenureMonths, Enum.Parse<RepaymentType>(m.RepaymentType),
            m.EmploymentType, m.MonthlyIncome, m.MonthlyObligations, m.BusinessVintageMonths, m.GoldValuation, m.MinRate, m.MaxRate,
            m.MaxFoirPct, m.MaxLtvPct);
        var result = Scorecard.Evaluate(input, report);
        var assessment = CreditAssessment.Create(m.ApplicationId, m.ApplicationNumber, m.CustomerId, input, report, result,
            JsonSerializer.Serialize(result.Rules, Json), now);
        db.Assessments.Add(assessment);

        if (result.Outcome == AssessmentOutcome.Ineligible)
        {
            bus.Publish(new CreditAssessmentFailed(m.ApplicationId, assessment.Id, assessment.FailedRulesSummary), m.ApplicationId);
            return;
        }

        db.ReviewTasks.Add(ReviewTask.Open(assessment, ReviewStage.OfficerReview, now));
        bus.Publish(new CreditAssessmentCompleted(m.ApplicationId, assessment.Id, result.Outcome.ToString(), result.RiskGrade,
            result.EligibleAmount, result.RecommendedRate), m.ApplicationId);
    }

    public async Task<Result<AssessmentDto>> GetByApplicationAsync(Guid applicationId, CancellationToken ct)
    {
        var a = await db.Assessments.AsNoTracking().SingleOrDefaultAsync(x => x.ApplicationId == applicationId, ct);
        if (a is null) return Error.NotFound("Assessment");
        var b = await db.BureauReports.AsNoTracking().SingleAsync(x => x.Id == a.BureauReportId, ct);
        return ToDto(a, b);
    }

    /// <summary>The applicant's own credit check; another customer's application is reported as not found.</summary>
    public async Task<Result<CustomerCreditCheckDto>> GetForCustomerAsync(Guid applicationId, Guid customerId, CancellationToken ct)
    {
        var a = await db.Assessments.AsNoTracking().SingleOrDefaultAsync(x => x.ApplicationId == applicationId && x.CustomerId == customerId, ct);
        if (a is null) return Error.NotFound("Credit check");
        var b = await db.BureauReports.AsNoTracking().SingleAsync(x => x.Id == a.BureauReportId, ct);
        return new CustomerCreditCheckDto(a.ApplicationId, b.Bureau.ToString(), b.Score, b.PulledAt, b.ActiveAccounts, b.Enquiries6M,
            a.Outcome.ToString(), a.RiskGrade, a.EligibleAmount, a.FoirPct, a.LtvPct,
            JsonSerializer.Deserialize<List<RuleEvaluation>>(a.RuleResults, Json) ?? [], a.AssessedAt);
    }

    internal static AssessmentDto ToDto(CreditAssessment a, BureauReport b) => new(
        a.Id, a.ApplicationId, a.ApplicationNumber, a.CustomerId, a.ProductCode, a.Outcome.ToString(), a.InternalScore, a.RiskGrade,
        a.RequestedAmount, a.TenureMonths, a.MonthlyIncome, a.ExistingEmi, a.ProposedEmi, a.FoirPct, a.LtvPct, a.GoldValuation,
        a.EligibleAmount, a.RecommendedRate, a.MinRate, a.MaxRate,
        JsonSerializer.Deserialize<List<RuleEvaluation>>(a.RuleResults, Json) ?? [],
        new BureauSummaryDto(b.Bureau.ToString(), b.Score, b.ActiveAccounts, b.TotalOutstanding, b.OverdueAmount, b.MaxDpd12M,
            b.Enquiries6M, b.HasWriteOff, b.PulledAt),
        a.ScorecardVersion, a.AssessedAt);
}

/// <summary>Keeps the local document verification state that gates recommendation and approval.</summary>
public sealed class DocumentCheckHandler(ICreditDbContext db) : IMessageHandler<ApplicationDocumentsReviewed>
{
    public async Task HandleAsync(ApplicationDocumentsReviewed m, MessageContext context, CancellationToken ct)
    {
        var check = await db.DocumentChecks.SingleOrDefaultAsync(c => c.ApplicationId == m.ApplicationId, ct);
        if (check is null)
        {
            check = ApplicationDocumentCheck.Create(m.ApplicationId);
            db.DocumentChecks.Add(check);
        }
        check.Apply(m.AllRequiredVerified, m.VerifiedCount, m.RequiredCount, m.AsOf);
    }
}

/// <summary>Exposure compensation and utilisation driven by the loan saga and disbursement.</summary>
public sealed class ExposureHandlers(ICreditDbContext db, IMessagePublisher bus, TimeProvider clock)
    : IMessageHandler<ReleaseExposure>, IMessageHandler<DisbursementCompleted>
{
    public async Task HandleAsync(ReleaseExposure m, MessageContext context, CancellationToken ct)
    {
        var entries = await db.ExposureEntries.Where(e => e.ApplicationId == m.ApplicationId).ToListAsync(ct);
        var reserve = entries.SingleOrDefault(e => e.EntryType == ExposureEntryType.Reserve);
        var alreadyClosed = entries.Any(e => e.EntryType is ExposureEntryType.Release or ExposureEntryType.Utilise);

        if (reserve is not null && !alreadyClosed)
        {
            var exposure = await db.Exposures.SingleAsync(x => x.CustomerId == m.CustomerId, ct);
            db.ExposureEntries.Add(exposure.Release(m.ApplicationId, reserve.Amount, clock.GetUtcNow()));
        }

        // Always confirm, even if nothing was reserved, so the saga can finish compensating.
        bus.Publish(new ExposureReleased(m.ApplicationId, m.CustomerId), m.ApplicationId);
    }

    public async Task HandleAsync(DisbursementCompleted m, MessageContext context, CancellationToken ct)
    {
        var entries = await db.ExposureEntries.Where(e => e.ApplicationId == m.ApplicationId).ToListAsync(ct);
        var reserve = entries.SingleOrDefault(e => e.EntryType == ExposureEntryType.Reserve);
        if (reserve is null || entries.Any(e => e.EntryType is ExposureEntryType.Utilise or ExposureEntryType.Release)) return;

        var exposure = await db.Exposures.SingleAsync(x => x.CustomerId == m.CustomerId, ct);
        db.ExposureEntries.Add(exposure.Utilise(m.ApplicationId, reserve.Amount, clock.GetUtcNow()));
    }
}
