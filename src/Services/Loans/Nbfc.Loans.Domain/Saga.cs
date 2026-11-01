using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Loans.Domain;

public enum SagaState
{
    KycPending, CreditCheckPending, UnderReview, Sanctioned, DisbursementPending,
    Compensating, Disbursed, Rejected, Cancelled,
}

/// <summary>Workflow bookkeeping for one application (correlation id = application id).</summary>
public sealed class LoanSagaState
{
    private LoanSagaState() { }

    public Guid CorrelationId { get; private set; }
    public SagaState CurrentState { get; private set; }
    public Guid CustomerId { get; private set; }
    public string ProductCode { get; private set; } = "";
    public Guid? KycCaseId { get; set; }
    public Guid? AssessmentId { get; set; }
    public Guid? ExposureEntryId { get; set; }
    public Guid? SanctionId { get; set; }
    public Guid? LoanAccountId { get; set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public bool IsFinal => CurrentState is SagaState.Disbursed or SagaState.Rejected or SagaState.Cancelled;

    public static LoanSagaState Start(LoanApplication app, DateTimeOffset now) => new()
    {
        CorrelationId = app.Id,
        CustomerId = app.CustomerId,
        ProductCode = app.ProductCode,
        CurrentState = SagaState.KycPending,
        StartedAt = now,
        UpdatedAt = now,
    };

    public void TransitionTo(SagaState next, DateTimeOffset now, string? failureReason = null)
    {
        CurrentState = next;
        UpdatedAt = now;
        if (failureReason is not null) FailureReason = failureReason;
        if (IsFinal) CompletedAt = now;
    }
}

public enum TimeoutType { SanctionAcceptance }

public sealed class SagaTimeout : Entity
{
    private SagaTimeout() { }

    public Guid CorrelationId { get; private set; }
    public TimeoutType TimeoutType { get; private set; }
    public DateTimeOffset DueAt { get; private set; }
    public DateTimeOffset? FiredAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    public static SagaTimeout Schedule(Guid correlationId, TimeoutType type, DateTimeOffset dueAt) =>
        new() { CorrelationId = correlationId, TimeoutType = type, DueAt = dueAt };

    public void Fire(DateTimeOffset now) => FiredAt = now;
    public void Cancel(DateTimeOffset now) => CancelledAt ??= now;
}
