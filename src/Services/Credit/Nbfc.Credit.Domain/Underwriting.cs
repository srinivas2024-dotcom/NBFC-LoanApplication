using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Credit.Domain;

public enum ReviewStage { OfficerReview, CreditApproval }
public enum ReviewTaskStatus { Open, Claimed, Completed, Cancelled }
public enum DecisionType { Recommend, NotRecommend, Approve, Reject }

/// <summary>One step in the review queue. Loan Officers work OfficerReview, Credit Managers work CreditApproval.</summary>
public sealed class ReviewTask : AuditableEntity
{
    private ReviewTask() { }

    public Guid ApplicationId { get; private set; }
    public string ApplicationNumber { get; private set; } = "";
    public Guid AssessmentId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string ProductCode { get; private set; } = "";
    public decimal RequestedAmount { get; private set; }
    public string RiskGrade { get; private set; } = "";
    public AssessmentOutcome Outcome { get; private set; }
    public ReviewStage Stage { get; private set; }
    public ReviewTaskStatus Status { get; private set; } = ReviewTaskStatus.Open;
    public int Priority { get; private set; }
    public Guid? AssignedTo { get; private set; }
    public DateTimeOffset? ClaimedAt { get; private set; }
    public DateTimeOffset DueAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public static ReviewTask Open(CreditAssessment a, ReviewStage stage, DateTimeOffset now) => new()
    {
        ApplicationId = a.ApplicationId,
        ApplicationNumber = a.ApplicationNumber,
        AssessmentId = a.Id,
        CustomerId = a.CustomerId,
        ProductCode = a.ProductCode,
        RequestedAmount = a.RequestedAmount,
        RiskGrade = a.RiskGrade,
        Outcome = a.Outcome,
        Stage = stage,
        // Gold loans are same-day products; refer cases need more attention than clean eligible ones.
        Priority = a.ProductCode == "GL" ? 1 : a.Outcome == AssessmentOutcome.Refer ? 2 : 3,
        DueAt = now + (a.ProductCode == "GL" ? TimeSpan.FromHours(4) : TimeSpan.FromHours(48)),
    };

    public void Claim(Guid userId, DateTimeOffset now)
    {
        if (Status is ReviewTaskStatus.Completed or ReviewTaskStatus.Cancelled)
            throw new DomainException("task.closed", "This task is already closed.");
        if (Status == ReviewTaskStatus.Claimed && AssignedTo != userId)
            throw new DomainException("task.claimed", "This task is already claimed by another user.");
        Status = ReviewTaskStatus.Claimed;
        AssignedTo = userId;
        ClaimedAt ??= now;
    }

    public void Complete(Guid userId, DateTimeOffset now)
    {
        Claim(userId, now);
        Status = ReviewTaskStatus.Completed;
        CompletedAt = now;
    }
}

public sealed class UnderwritingDecision : Entity
{
    private UnderwritingDecision() { }

    public Guid ApplicationId { get; private set; }
    public Guid ReviewTaskId { get; private set; }
    public DecisionType Decision { get; private set; }
    public Guid DecidedBy { get; private set; }
    public string DecidedByName { get; private set; } = "";
    public string DecidedByRole { get; private set; } = "";
    public decimal? ApprovedAmount { get; private set; }
    public decimal? ApprovedRate { get; private set; }
    public int? ApprovedTenureMonths { get; private set; }
    public string? Conditions { get; private set; }
    public string Remarks { get; private set; } = "";
    public DateTimeOffset DecidedAt { get; private set; }

    public static UnderwritingDecision Record(ReviewTask task, DecisionType decision, Guid by, string byName, string role, string remarks,
        DateTimeOffset now, decimal? amount = null, decimal? rate = null, int? tenure = null, string? conditions = null) => new()
    {
        ApplicationId = task.ApplicationId,
        ReviewTaskId = task.Id,
        Decision = decision,
        DecidedBy = by,
        DecidedByName = byName,
        DecidedByRole = role,
        Remarks = remarks,
        DecidedAt = now,
        ApprovedAmount = amount,
        ApprovedRate = rate,
        ApprovedTenureMonths = tenure,
        Conditions = conditions,
    };
}

/// <summary>Delegated lending authority: the largest amount and weakest grade a role may approve per product.</summary>
public sealed class AuthorityLimit : Entity
{
    private AuthorityLimit() { }

    public string Role { get; private set; } = "";
    public string ProductCode { get; private set; } = "";
    public decimal MaxAmount { get; private set; }
    public string MaxRiskGrade { get; private set; } = "E";
    public bool IsActive { get; private set; } = true;

    public static AuthorityLimit Create(string role, string productCode, decimal maxAmount, string maxGrade) =>
        new() { Role = role, ProductCode = productCode, MaxAmount = maxAmount, MaxRiskGrade = maxGrade };

    public void Update(decimal maxAmount, string maxGrade, bool isActive)
    {
        if (Scorecard.GradeRank(maxGrade) < 0) throw new DomainException("authority.grade", "Grade must be A–E.");
        MaxAmount = maxAmount;
        MaxRiskGrade = maxGrade;
        IsActive = isActive;
    }

    public bool Covers(decimal amount, string grade) =>
        IsActive && amount <= MaxAmount && Scorecard.GradeRank(grade) <= Scorecard.GradeRank(MaxRiskGrade);
}
