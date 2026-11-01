using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Disbursements.Domain;

public enum DisbursementStatus { Pending, Succeeded, Failed }
public enum PayoutMode { Imps, Neft, Rtgs }

public sealed class Disbursement : AuditableEntity
{
    private readonly List<PayoutAttempt> _attempts = [];

    private Disbursement() { }

    public Guid LoanAccountId { get; private set; }
    public Guid ApplicationId { get; private set; }
    public decimal Amount { get; private set; }
    public string? BeneficiaryName { get; private set; }
    public byte[]? BeneficiaryAccountEncrypted { get; private set; }
    public string? BeneficiaryAccountLast4 { get; private set; }
    public string? Ifsc { get; private set; }
    public PayoutMode Mode { get; private set; }
    public DisbursementStatus Status { get; private set; } = DisbursementStatus.Pending;

    /// <summary>Deterministic per application, so retries of the same command can never pay twice.</summary>
    public string IdempotencyKey { get; private set; } = "";
    public string? Utr { get; private set; }
    public string? FailureCode { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public IReadOnlyList<PayoutAttempt> Attempts => _attempts;

    public static Disbursement Request(LoanAccount account, DateTimeOffset now) => new()
    {
        LoanAccountId = account.Id,
        ApplicationId = account.ApplicationId,
        Amount = account.NetDisbursedAmount,
        Mode = account.NetDisbursedAmount <= 500_000 ? PayoutMode.Imps : PayoutMode.Neft,
        IdempotencyKey = $"DISB-{account.ApplicationId:N}",
        RequestedAt = now,
    };

    public void SetBeneficiary(string name, byte[] accountEncrypted, string last4, string ifsc)
    {
        BeneficiaryName = name;
        BeneficiaryAccountEncrypted = accountEncrypted;
        BeneficiaryAccountLast4 = last4;
        Ifsc = ifsc;
    }

    public PayoutAttempt StartAttempt(DateTimeOffset now)
    {
        var attempt = PayoutAttempt.Start(Id, _attempts.Count + 1, now);
        _attempts.Add(attempt);
        return attempt;
    }

    public void Succeed(string utr, DateTimeOffset now)
    {
        Status = DisbursementStatus.Succeeded;
        Utr = utr;
        CompletedAt = now;
    }

    public void Fail(string code, string reason, DateTimeOffset now)
    {
        Status = DisbursementStatus.Failed;
        FailureCode = code;
        FailureReason = reason;
        CompletedAt = now;
    }
}

public sealed class PayoutAttempt : Entity
{
    private PayoutAttempt() { }

    public Guid DisbursementId { get; private set; }
    public int AttemptNo { get; private set; }
    public string Status { get; private set; } = "Started";
    public string? ProviderReference { get; private set; }
    public string? ResponseCode { get; private set; }
    public string? Message { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    internal static PayoutAttempt Start(Guid disbursementId, int no, DateTimeOffset now) =>
        new() { DisbursementId = disbursementId, AttemptNo = no, StartedAt = now };

    public void Complete(string status, string? reference, string? code, string? message, DateTimeOffset now)
    {
        Status = status;
        ProviderReference = reference;
        ResponseCode = code;
        Message = message;
        CompletedAt = now;
    }
}
