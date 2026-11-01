using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Credit;
using Nbfc.Credit.Domain;

namespace Nbfc.Credit.Application;

public sealed record ReviewTaskDto(
    Guid Id, Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string ProductCode, decimal RequestedAmount, string RiskGrade,
    string Outcome, string Stage, string Status, int Priority, Guid? AssignedTo, DateTimeOffset CreatedAt, DateTimeOffset DueAt,
    DateTimeOffset? CompletedAt, bool IsOverdue);

public sealed record DecisionDto(
    string Decision, Guid DecidedBy, string DecidedByName, string DecidedByRole, decimal? ApprovedAmount, decimal? ApprovedRate,
    int? ApprovedTenureMonths, string? Conditions, string Remarks, DateTimeOffset DecidedAt);

public sealed record ReviewTaskDetailDto(ReviewTaskDto Task, AssessmentDto Assessment, IReadOnlyList<DecisionDto> Decisions);

public sealed record RecommendCommand(bool Recommend, string Remarks);

public sealed record DecideCommand(bool Approve, decimal? Amount, decimal? InterestRate, int? TenureMonths, string? Conditions, string Remarks);

public sealed record AuthorityLimitDto(Guid Id, string Role, string ProductCode, decimal MaxAmount, string MaxRiskGrade, bool IsActive);

public sealed record ExposureDto(Guid CustomerId, decimal ExposureLimit, decimal ReservedAmount, decimal UtilisedAmount, decimal Available);

/// <summary>
/// Two-step underwriting: Loan Officer recommends, Credit Manager approves within delegated authority.
/// Maker-checker: the approver can never be the person who recommended.
/// </summary>
public sealed class UnderwritingService(ICreditDbContext db, IMessagePublisher bus, ICurrentUser user, TimeProvider clock)
{
    public async Task<PagedResult<ReviewTaskDto>> QueueAsync(string? stage, string? status, bool mineOnly, int page, int pageSize, CancellationToken ct)
    {
        var q = db.ReviewTasks.AsNoTracking();
        if (Enum.TryParse<ReviewStage>(stage, true, out var st)) q = q.Where(t => t.Stage == st);
        else if (user.IsInRole(Roles.LoanOfficer) && !user.IsInRole(Roles.CreditManager)) q = q.Where(t => t.Stage == ReviewStage.OfficerReview);
        else if (user.IsInRole(Roles.CreditManager) && !user.IsInRole(Roles.LoanOfficer)) q = q.Where(t => t.Stage == ReviewStage.CreditApproval);

        if (Enum.TryParse<ReviewTaskStatus>(status, true, out var s)) q = q.Where(t => t.Status == s);
        else q = q.Where(t => t.Status == ReviewTaskStatus.Open || t.Status == ReviewTaskStatus.Claimed);
        if (mineOnly) q = q.Where(t => t.AssignedTo == user.UserId);

        var paged = await q.OrderBy(t => t.Priority).ThenBy(t => t.CreatedAt).ToPagedAsync(page, pageSize, ct);
        var now = clock.GetUtcNow();
        return new PagedResult<ReviewTaskDto>(paged.Items.Select(t => ToDto(t, now)).ToList(), paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<Result<ReviewTaskDetailDto>> GetAsync(Guid taskId, CancellationToken ct)
    {
        var task = await db.ReviewTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null) return Error.NotFound("Review task");
        var assessment = await db.Assessments.AsNoTracking().SingleAsync(a => a.Id == task.AssessmentId, ct);
        var bureau = await db.BureauReports.AsNoTracking().SingleAsync(b => b.Id == assessment.BureauReportId, ct);
        var decisions = await db.Decisions.AsNoTracking().Where(d => d.ApplicationId == task.ApplicationId).OrderBy(d => d.DecidedAt).ToListAsync(ct);
        return new ReviewTaskDetailDto(ToDto(task, clock.GetUtcNow()), AssessmentService.ToDto(assessment, bureau), decisions.Select(ToDto).ToList());
    }

    public async Task<Result<ReviewTaskDto>> ClaimAsync(Guid taskId, CancellationToken ct)
    {
        var task = await db.ReviewTasks.SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null) return Error.NotFound("Review task");
        if (!CanWork(task)) return Error.Forbidden("This task belongs to a different review stage.");
        task.Claim(user.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return ToDto(task, clock.GetUtcNow());
    }

    /// <summary>Loan Officer recommendation; always forwards the case to a Credit Manager for the final decision.</summary>
    public async Task<Result<ReviewTaskDto>> RecommendAsync(Guid taskId, RecommendCommand cmd, CancellationToken ct)
    {
        var task = await db.ReviewTasks.SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null) return Error.NotFound("Review task");
        if (task.Stage != ReviewStage.OfficerReview) return Error.Validation("task.stage", "Recommendations are made at the officer review stage.");
        if (cmd.Recommend && await DocumentsNotVerifiedAsync(task.ApplicationId, "recommend this application", ct) is { } blocked) return blocked;

        var now = clock.GetUtcNow();
        task.Complete(user.UserId, now);
        db.Decisions.Add(UnderwritingDecision.Record(task, cmd.Recommend ? DecisionType.Recommend : DecisionType.NotRecommend,
            user.UserId, user.Name ?? "", Roles.LoanOfficer, cmd.Remarks, now));

        var assessment = await db.Assessments.SingleAsync(a => a.Id == task.AssessmentId, ct);
        db.ReviewTasks.Add(ReviewTask.Open(assessment, ReviewStage.CreditApproval, now));
        await db.SaveChangesAsync(ct);
        return ToDto(task, now);
    }

    public async Task<Result<ReviewTaskDto>> DecideAsync(Guid taskId, DecideCommand cmd, CancellationToken ct)
    {
        var task = await db.ReviewTasks.SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null) return Error.NotFound("Review task");
        if (task.Stage != ReviewStage.CreditApproval) return Error.Validation("task.stage", "Final decisions are made at the credit approval stage.");

        var recommender = await db.Decisions
            .Where(d => d.ApplicationId == task.ApplicationId && (d.Decision == DecisionType.Recommend || d.Decision == DecisionType.NotRecommend))
            .OrderByDescending(d => d.DecidedAt).Select(d => (Guid?)d.DecidedBy).FirstOrDefaultAsync(ct);
        if (recommender == user.UserId)
            return Error.Forbidden("Maker-checker: you recommended this application, so another Credit Manager must decide it.");

        var assessment = await db.Assessments.SingleAsync(a => a.Id == task.AssessmentId, ct);
        var now = clock.GetUtcNow();

        if (!cmd.Approve)
        {
            task.Complete(user.UserId, now);
            db.Decisions.Add(UnderwritingDecision.Record(task, DecisionType.Reject, user.UserId, user.Name ?? "", Roles.CreditManager, cmd.Remarks, now));
            bus.Publish(new UnderwritingRejected(task.ApplicationId, task.CustomerId, cmd.Remarks), task.ApplicationId);
            await db.SaveChangesAsync(ct);
            return ToDto(task, now);
        }

        if (await DocumentsNotVerifiedAsync(task.ApplicationId, "approve this application", ct) is { } blocked) return blocked;

        var amount = cmd.Amount ?? Math.Min(assessment.RequestedAmount, assessment.EligibleAmount);
        var rate = cmd.InterestRate ?? assessment.RecommendedRate;
        var tenure = cmd.TenureMonths ?? assessment.TenureMonths;
        if (amount <= 0 || amount > assessment.RequestedAmount)
            return Error.Validation("decision.amount", $"Approved amount must be between ₹1 and the requested ₹{assessment.RequestedAmount:N0}.");
        if (rate < assessment.MinRate || rate > assessment.MaxRate)
            return Error.Validation("decision.rate", $"Rate must be within the product band {assessment.MinRate}%–{assessment.MaxRate}%.");
        if (tenure <= 0 || tenure > assessment.TenureMonths)
            return Error.Validation("decision.tenure", $"Tenure must be between 1 and {assessment.TenureMonths} months.");
        if (assessment.GoldValuation is { } valuation && amount > valuation * 0.75m)
            return Error.Validation("decision.ltv", "Approved amount would breach the 75% LTV cap.");

        var limits = await db.AuthorityLimits.Where(l => l.Role == Roles.CreditManager && l.ProductCode == task.ProductCode).ToListAsync(ct);
        if (!limits.Any(l => l.Covers(amount, assessment.RiskGrade)))
            return Error.Forbidden($"₹{amount:N0} at grade {assessment.RiskGrade} is outside your delegated authority for {task.ProductCode}.");

        var exposure = await db.Exposures.SingleOrDefaultAsync(e => e.CustomerId == task.CustomerId, ct);
        if (exposure is null)
        {
            exposure = CustomerExposure.Open(task.CustomerId);
            db.Exposures.Add(exposure);
        }
        var reservation = exposure.Reserve(task.ApplicationId, amount, now);
        db.ExposureEntries.Add(reservation);

        task.Complete(user.UserId, now);
        db.Decisions.Add(UnderwritingDecision.Record(task, DecisionType.Approve, user.UserId, user.Name ?? "", Roles.CreditManager, cmd.Remarks,
            now, amount, rate, tenure, cmd.Conditions));
        bus.Publish(new UnderwritingApproved(task.ApplicationId, task.CustomerId, amount, rate, tenure, cmd.Conditions, user.UserId, reservation.Id),
            task.ApplicationId);
        await db.SaveChangesAsync(ct);
        return ToDto(task, now);
    }

    public async Task<IReadOnlyList<AuthorityLimitDto>> AuthorityLimitsAsync(CancellationToken ct) =>
        (await db.AuthorityLimits.AsNoTracking().OrderBy(l => l.Role).ThenBy(l => l.ProductCode).ToListAsync(ct))
        .Select(l => new AuthorityLimitDto(l.Id, l.Role, l.ProductCode, l.MaxAmount, l.MaxRiskGrade, l.IsActive)).ToList();

    public async Task<Result<AuthorityLimitDto>> UpdateAuthorityLimitAsync(Guid id, decimal maxAmount, string maxGrade, bool isActive, CancellationToken ct)
    {
        var l = await db.AuthorityLimits.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (l is null) return Error.NotFound("Authority limit");
        l.Update(maxAmount, maxGrade.ToUpperInvariant(), isActive);
        await db.SaveChangesAsync(ct);
        return new AuthorityLimitDto(l.Id, l.Role, l.ProductCode, l.MaxAmount, l.MaxRiskGrade, l.IsActive);
    }

    public async Task<ExposureDto> ExposureAsync(Guid customerId, CancellationToken ct)
    {
        var e = await db.Exposures.AsNoTracking().SingleOrDefaultAsync(x => x.CustomerId == customerId, ct) ?? CustomerExposure.Open(customerId);
        return new ExposureDto(e.CustomerId, e.ExposureLimit, e.ReservedAmount, e.UtilisedAmount, e.Available);
    }

    /// <summary>Recommendation and approval need every required document verified (state relayed from Loans).</summary>
    private async Task<Error?> DocumentsNotVerifiedAsync(Guid applicationId, string action, CancellationToken ct)
    {
        var check = await db.DocumentChecks.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationId == applicationId, ct);
        if (check is { AllRequiredVerified: true }) return null;
        var progress = check is null ? "" : $" ({check.VerifiedCount} of {check.RequiredCount} verified)";
        return Error.Conflict("documents.not_verified",
            $"All required documents must be verified by a Loan Officer before you {action}{progress}.");
    }

    private bool CanWork(ReviewTask t) => t.Stage switch
    {
        ReviewStage.OfficerReview => user.IsInRole(Roles.LoanOfficer),
        ReviewStage.CreditApproval => user.IsInRole(Roles.CreditManager),
        _ => false,
    };

    private static ReviewTaskDto ToDto(ReviewTask t, DateTimeOffset now) => new(
        t.Id, t.ApplicationId, t.ApplicationNumber, t.CustomerId, t.ProductCode, t.RequestedAmount, t.RiskGrade, t.Outcome.ToString(),
        t.Stage.ToString(), t.Status.ToString(), t.Priority, t.AssignedTo, t.CreatedAt, t.DueAt, t.CompletedAt,
        t.CompletedAt is null && now > t.DueAt);

    private static DecisionDto ToDto(UnderwritingDecision d) => new(
        d.Decision.ToString(), d.DecidedBy, d.DecidedByName, d.DecidedByRole, d.ApprovedAmount, d.ApprovedRate, d.ApprovedTenureMonths,
        d.Conditions, d.Remarks, d.DecidedAt);
}

public static class DependencyInjection
{
    public static IServiceCollection AddCreditApplication(this IServiceCollection services)
    {
        services.AddScoped<AssessmentService>();
        services.AddScoped<UnderwritingService>();
        services.AddScoped<ExposureHandlers>();
        services.AddScoped<DocumentCheckHandler>();
        return services;
    }
}
