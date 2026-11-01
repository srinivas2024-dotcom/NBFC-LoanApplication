using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Credit;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Loans;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application.Saga;

/// <summary>
/// Orchestrates Application → KYC → Credit → Underwriting → Sanction → Acceptance → Disbursement, with
/// compensation (exposure release, sanction revocation, gold release) when the flow cannot complete.
/// Every handler checks the current state first, so duplicate or late messages are ignored safely.
/// State, application changes and outgoing commands are committed in one transaction (outbox).
/// </summary>
public sealed partial class LoanSaga(
    ILoansDbContext db,
    IMessagePublisher bus,
    IBusinessNumberGenerator numbers,
    IOptions<LoanSagaOptions> options,
    TimeProvider clock,
    ILogger<LoanSaga> logger) :
    IMessageHandler<KycVerified>,
    IMessageHandler<KycRejected>,
    IMessageHandler<KycManualReviewRequired>,
    IMessageHandler<CreditAssessmentCompleted>,
    IMessageHandler<CreditAssessmentFailed>,
    IMessageHandler<UnderwritingApproved>,
    IMessageHandler<UnderwritingRejected>,
    IMessageHandler<SanctionAcceptanceTimedOut>,
    IMessageHandler<DisbursementCompleted>,
    IMessageHandler<DisbursementFailed>,
    IMessageHandler<ExposureReleased>
{
    private const string Actor = "system";

    // ---- Started / driven by the API ----------------------------------------------------------

    public void Start(LoanApplication app)
    {
        var state = LoanSagaState.Start(app, clock.GetUtcNow());
        db.SagaStates.Add(state);
        bus.Publish(new LoanApplicationSubmitted(app.Id, app.ApplicationNumber, app.CustomerId, app.ProductCode, app.RequestedAmount), app.Id);
        bus.Publish(new VerifyKyc(app.Id, app.CustomerId), app.Id);
        Move(app, state, SagaState.KycPending, ApplicationStatus.KycPending, "KYC verification started");
    }

    public async Task OnSanctionAcceptedAsync(LoanApplication app, Sanction sanction, CancellationToken ct)
    {
        var state = await db.SagaStates.SingleAsync(s => s.CorrelationId == app.Id, ct);
        if (state.CurrentState != SagaState.Sanctioned) throw new InvalidOperationException($"Saga is in {state.CurrentState}.");

        await CancelTimeoutsAsync(app.Id, ct);
        bus.Publish(new SanctionAccepted(app.Id, app.CustomerId, sanction.Id), app.Id);
        bus.Publish(new InitiateDisbursement(app.Id, app.ApplicationNumber, app.CustomerId, app.ProductCode, sanction.SanctionedAmount,
            sanction.ProcessingFee + sanction.GstOnFee, sanction.NetDisbursalAmount, sanction.InterestRateAnnual, sanction.TenureMonths,
            sanction.RepaymentType.ToString()), app.Id);
        Move(app, state, SagaState.DisbursementPending, ApplicationStatus.DisbursementPending, "Sanction accepted; disbursement initiated");
    }

    public async Task OnSanctionDeclinedAsync(LoanApplication app, string reason, CancellationToken ct)
    {
        var state = await db.SagaStates.SingleAsync(s => s.CorrelationId == app.Id, ct);
        if (state.CurrentState == SagaState.Sanctioned) await CompensateAsync(app, state, $"Sanction declined: {reason}", ct);
    }

    public async Task OnWithdrawnAsync(Guid applicationId, CancellationToken ct)
    {
        var state = await db.SagaStates.SingleOrDefaultAsync(s => s.CorrelationId == applicationId, ct);
        state?.TransitionTo(SagaState.Cancelled, clock.GetUtcNow(), "Withdrawn by customer");
    }

    // ---- KYC ------------------------------------------------------------------------------

    public async Task HandleAsync(KycVerified m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.KycPending, ct) is not ({ } state, { } app)) return;
        state.KycCaseId = m.KycCaseId;

        var product = await db.Products.SingleAsync(p => p.Id == app.ProductId, ct);
        var a = app.Applicant;
        bus.Publish(new RunCreditAssessment(app.Id, app.ApplicationNumber, app.CustomerId, app.ProductCode, app.RequestedAmount,
            app.TenureMonths, app.RepaymentType.ToString(), a.EmploymentType.ToString(), a.MonthlyIncome, a.MonthlyObligations,
            a.BusinessVintageMonths, app.GoldPledge?.ValuationAmount, product.MinRateAnnual, product.MaxRateAnnual,
            product.MaxFoirPct, product.MaxLtvPct), app.Id);
        Move(app, state, SagaState.CreditCheckPending, ApplicationStatus.CreditCheckPending, "KYC verified; credit assessment started");
    }

    public async Task HandleAsync(KycManualReviewRequired m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.KycPending, ct) is not ({ } state, { } app)) return;
        state.KycCaseId = m.KycCaseId;
        app.MoveTo(ApplicationStatus.KycManualReview, "KYC needs manual review by a loan officer", Actor, clock.GetUtcNow());
        PublishStatus(app);
    }

    public async Task HandleAsync(KycRejected m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.KycPending, ct) is not ({ } state, { } app)) return;
        Reject(app, state, $"KYC rejected: {m.Reason}");
    }

    // ---- Credit & underwriting -------------------------------------------------------------

    public async Task HandleAsync(CreditAssessmentCompleted m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.CreditCheckPending, ct) is not ({ } state, { } app)) return;
        state.AssessmentId = m.AssessmentId;
        app.RecordCreditView(m.RiskGrade, m.EligibleAmount);
        Move(app, state, SagaState.UnderReview, ApplicationStatus.UnderReview, $"Credit assessment {m.Outcome}; awaiting underwriting decision");
    }

    public async Task HandleAsync(CreditAssessmentFailed m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.CreditCheckPending, ct) is not ({ } state, { } app)) return;
        state.AssessmentId = m.AssessmentId;
        Reject(app, state, $"Not eligible: {m.Reason}");
    }

    public async Task HandleAsync(UnderwritingApproved m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.UnderReview, ct) is not ({ } state, { } app)) return;
        state.ExposureEntryId = m.ExposureEntryId;

        var now = clock.GetUtcNow();
        var product = await db.Products.SingleAsync(p => p.Id == app.ProductId, ct);
        var number = await numbers.NextAsync("SN", "sanction_number_seq", ct);
        var sanction = Sanction.Issue(app, product, number, m.ApprovedAmount, m.InterestRate, m.TenureMonths, m.Conditions, now,
            TimeSpan.FromDays(options.Value.SanctionValidityDays));
        db.Sanctions.Add(sanction);
        state.SanctionId = sanction.Id;
        db.SagaTimeouts.Add(SagaTimeout.Schedule(app.Id, TimeoutType.SanctionAcceptance, sanction.ExpiresAt));

        bus.Publish(new SanctionIssued(app.Id, app.ApplicationNumber, app.CustomerId, sanction.SanctionNumber, sanction.SanctionedAmount,
            sanction.InterestRateAnnual, sanction.TenureMonths, sanction.InstallmentAmount, sanction.Apr, sanction.ExpiresAt), app.Id);
        Move(app, state, SagaState.Sanctioned, ApplicationStatus.Sanctioned,
            $"Sanctioned ₹{sanction.SanctionedAmount:N0} at {sanction.InterestRateAnnual}% p.a.; awaiting your acceptance");
    }

    public async Task HandleAsync(UnderwritingRejected m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.UnderReview, ct) is not ({ } state, { } app)) return;
        Reject(app, state, $"Declined by underwriting: {m.Reason}");
    }

    // ---- Sanction timeout --------------------------------------------------------------------

    public async Task HandleAsync(SanctionAcceptanceTimedOut m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.Sanctioned, ct) is not ({ } state, { } app)) return;
        var sanction = await db.Sanctions.SingleAsync(s => s.Id == state.SanctionId, ct);
        sanction.Expire();
        await CompensateAsync(app, state, "Sanction expired without acceptance", ct);
    }

    // ---- Disbursement ------------------------------------------------------------------------

    public async Task HandleAsync(DisbursementCompleted m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.DisbursementPending, ct) is not ({ } state, { } app)) return;
        state.LoanAccountId = m.LoanAccountId;
        app.GoldPledge?.Pledge(clock.GetUtcNow());
        Move(app, state, SagaState.Disbursed, ApplicationStatus.Disbursed,
            $"₹{m.DisbursedAmount:N2} disbursed (UTR {m.Utr}); loan account {m.LoanAccountNumber}");
    }

    public async Task HandleAsync(DisbursementFailed m, MessageContext context, CancellationToken ct)
    {
        if (await LoadAsync(m.ApplicationId, SagaState.DisbursementPending, ct) is not ({ } state, { } app)) return;
        var sanction = await db.Sanctions.SingleAsync(s => s.Id == state.SanctionId, ct);
        sanction.Revoke($"Disbursement failed: {m.Reason}");
        await CompensateAsync(app, state, $"Disbursement failed: {m.Reason}", ct);
    }

    public async Task HandleAsync(ExposureReleased m, MessageContext context, CancellationToken ct)
    {
        var state = await db.SagaStates.SingleOrDefaultAsync(s => s.CorrelationId == m.ApplicationId, ct);
        if (state?.CurrentState != SagaState.Compensating) return;
        state.TransitionTo(SagaState.Cancelled, clock.GetUtcNow());
        LogCompensated(m.ApplicationId);
    }

    // ---- Helpers -------------------------------------------------------------------------

    /// <summary>Compensation: application cancelled, gold released, and Credit asked to release the reserved exposure.</summary>
    private async Task CompensateAsync(LoanApplication app, LoanSagaState state, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await CancelTimeoutsAsync(app.Id, ct);
        app.GoldPledge?.Release(now);
        bus.Publish(new ReleaseExposure(app.Id, app.CustomerId, reason), app.Id);
        state.TransitionTo(SagaState.Compensating, now, reason);
        app.MoveTo(ApplicationStatus.Cancelled, reason, Actor, now);
        PublishStatus(app);
    }

    private void Reject(LoanApplication app, LoanSagaState state, string reason)
    {
        app.GoldPledge?.Release(clock.GetUtcNow());
        state.TransitionTo(SagaState.Rejected, clock.GetUtcNow(), reason);
        app.MoveTo(ApplicationStatus.Rejected, reason, Actor, clock.GetUtcNow());
        PublishStatus(app);
    }

    private void Move(LoanApplication app, LoanSagaState state, SagaState next, ApplicationStatus status, string reason)
    {
        var now = clock.GetUtcNow();
        state.TransitionTo(next, now);
        app.MoveTo(status, reason, Actor, now);
        PublishStatus(app);
    }

    private void PublishStatus(LoanApplication app) =>
        bus.Publish(new LoanApplicationStatusChanged(app.Id, app.ApplicationNumber, app.CustomerId, app.Status.ToString(), app.StatusReason), app.Id);

    private async Task CancelTimeoutsAsync(Guid applicationId, CancellationToken ct)
    {
        var pending = await db.SagaTimeouts.Where(t => t.CorrelationId == applicationId && t.FiredAt == null && t.CancelledAt == null).ToListAsync(ct);
        foreach (var t in pending) t.Cancel(clock.GetUtcNow());
    }

    private async Task<(LoanSagaState State, LoanApplication App)?> LoadAsync(Guid? applicationId, SagaState expected, CancellationToken ct)
    {
        if (applicationId is not { } id) return null;
        var state = await db.SagaStates.SingleOrDefaultAsync(s => s.CorrelationId == id, ct);
        if (state is null || state.CurrentState != expected)
        {
            LogIgnored(id, state?.CurrentState.ToString() ?? "none", expected.ToString());
            return null;
        }

        var app = await db.Applications.Include(a => a.GoldPledge).ThenInclude(g => g!.Items).SingleAsync(a => a.Id == id, ct);
        return (state, app);
    }

    [LoggerMessage(LogLevel.Information, "Saga {ApplicationId}: message ignored in state {State} (expected {Expected})")]
    private partial void LogIgnored(Guid applicationId, string state, string expected);

    [LoggerMessage(LogLevel.Information, "Saga {ApplicationId}: compensation complete, exposure released")]
    private partial void LogCompensated(Guid applicationId);
}
