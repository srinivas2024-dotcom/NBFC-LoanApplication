using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Customers.Domain;

public enum KycCaseStatus { Pending, ManualReview, Verified, Rejected }
public enum KycTrigger { Saga, Customer }
public enum KycCheckType { Pan, Aadhaar, Ckyc, NameMatch, AgeCheck }
public enum CheckStatus { Passed, Failed, Inconclusive, Error }

public sealed record CheckOutcome(CheckStatus Status, string Provider, string Reference, decimal? Score, string? Detail);

/// <summary>One KYC attempt: a set of automated checks, optionally followed by a Loan Officer's manual decision.</summary>
public sealed class KycCase : AuditableEntity
{
    private readonly List<KycCheck> _checks = [];

    private KycCase() { }

    public Guid CustomerId { get; private set; }
    public Guid? LoanApplicationId { get; private set; }
    public KycCaseStatus Status { get; private set; }
    public KycTrigger TriggeredBy { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public string? DecisionReason { get; private set; }
    public IReadOnlyList<KycCheck> Checks => _checks;

    public static KycCase Start(Guid customerId, Guid? applicationId, KycTrigger trigger, DateTimeOffset now) =>
        new() { CustomerId = customerId, LoanApplicationId = applicationId, TriggeredBy = trigger, StartedAt = now, Status = KycCaseStatus.Pending };

    public void Record(KycCheckType type, CheckOutcome outcome, DateTimeOffset now) =>
        _checks.Add(KycCheck.Create(Id, type, outcome, now));

    /// <summary>Any failed check rejects; any inconclusive/error check needs a human; otherwise verified.</summary>
    public void Conclude(DateTimeOffset now)
    {
        var failed = _checks.FirstOrDefault(c => c.Status == CheckStatus.Failed);
        if (failed is not null)
        {
            Close(KycCaseStatus.Rejected, $"{failed.CheckType} check failed: {failed.Detail}", now);
        }
        else if (_checks.Any(c => c.Status is CheckStatus.Inconclusive or CheckStatus.Error))
        {
            Status = KycCaseStatus.ManualReview;
            DecisionReason = string.Join("; ", _checks.Where(c => c.Status is CheckStatus.Inconclusive or CheckStatus.Error)
                .Select(c => $"{c.CheckType}: {c.Detail}"));
        }
        else
        {
            Close(KycCaseStatus.Verified, "All automated checks passed.", now);
        }
    }

    public void Decide(bool approve, string reason, Guid officerId, DateTimeOffset now)
    {
        if (Status != KycCaseStatus.ManualReview)
            throw new DomainException("kyc_case.not_in_review", "Only cases in manual review can be decided.");
        ReviewedBy = officerId;
        Close(approve ? KycCaseStatus.Verified : KycCaseStatus.Rejected, reason, now);
    }

    private void Close(KycCaseStatus status, string reason, DateTimeOffset now)
    {
        Status = status;
        DecisionReason = reason;
        CompletedAt = now;
    }
}

public sealed class KycCheck : Entity
{
    private KycCheck() { }

    public Guid KycCaseId { get; private set; }
    public KycCheckType CheckType { get; private set; }
    public CheckStatus Status { get; private set; }
    public string Provider { get; private set; } = "";
    public string ProviderReference { get; private set; } = "";
    public decimal? Score { get; private set; }
    public string? Detail { get; private set; }
    public DateTimeOffset CheckedAt { get; private set; }

    internal static KycCheck Create(Guid caseId, KycCheckType type, CheckOutcome o, DateTimeOffset now) => new()
    {
        KycCaseId = caseId,
        CheckType = type,
        Status = o.Status,
        Provider = o.Provider,
        ProviderReference = o.Reference,
        Score = o.Score,
        Detail = o.Detail,
        CheckedAt = now,
    };
}
