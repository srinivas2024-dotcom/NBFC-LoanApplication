using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Loans.Domain;

public enum SanctionStatus { Issued, Accepted, Declined, Expired, Revoked }

/// <summary>
/// The lender's offer. Carries the Key Fact Statement figures (APR, fees, total cost) that RBI's digital lending
/// directions require the borrower to see before accepting.
/// </summary>
public sealed class Sanction : AuditableEntity
{
    public const decimal GstOnFeesPct = 18m;
    public static readonly TimeSpan CoolingOffPeriod = TimeSpan.FromDays(3);

    private Sanction() { }

    public Guid ApplicationId { get; private set; }
    public string SanctionNumber { get; private set; } = "";
    public decimal SanctionedAmount { get; private set; }
    public decimal InterestRateAnnual { get; private set; }
    public int TenureMonths { get; private set; }
    public RepaymentType RepaymentType { get; private set; }
    public decimal InstallmentAmount { get; private set; }
    public decimal ProcessingFee { get; private set; }
    public decimal GstOnFee { get; private set; }
    public decimal NetDisbursalAmount { get; private set; }
    public decimal Apr { get; private set; }
    public decimal TotalInterest { get; private set; }
    public decimal TotalRepayable { get; private set; }
    public string? Conditions { get; private set; }
    public SanctionStatus Status { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public string? AcceptanceIp { get; private set; }
    public DateTimeOffset? CoolingOffEndsAt { get; private set; }
    public string? DeclineOrRevokeReason { get; private set; }
    public string TermsVersion { get; private set; } = "2026-01";

    public static Sanction Issue(LoanApplication application, LoanProduct product, string number, decimal amount, decimal rate, int tenure,
        string? conditions, DateTimeOffset now, TimeSpan validity)
    {
        if (amount <= 0 || amount > application.RequestedAmount)
            throw new DomainException("sanction.amount", "Sanctioned amount must be positive and not exceed the requested amount.");

        var schedule = LoanMath.Schedule(amount, rate, tenure, DateOnly.FromDateTime(now.UtcDateTime).AddMonths(1), application.RepaymentType);
        var fee = product.ProcessingFeeFor(amount);
        var gst = Math.Round(fee * GstOnFeesPct / 100m, 2);
        var net = amount - fee - gst;

        return new Sanction
        {
            ApplicationId = application.Id,
            SanctionNumber = number,
            SanctionedAmount = amount,
            InterestRateAnnual = rate,
            TenureMonths = tenure,
            RepaymentType = application.RepaymentType,
            InstallmentAmount = schedule[0].Amount,
            ProcessingFee = fee,
            GstOnFee = gst,
            NetDisbursalAmount = net,
            Apr = LoanMath.Apr(net, schedule),
            TotalInterest = schedule.Sum(i => i.Interest),
            TotalRepayable = schedule.Sum(i => i.Amount),
            Conditions = conditions,
            Status = SanctionStatus.Issued,
            IssuedAt = now,
            ExpiresAt = now + validity,
        };
    }

    public void Accept(DateTimeOffset now, string? ip)
    {
        if (Status != SanctionStatus.Issued) throw new DomainException("sanction.not_open", "This sanction is no longer open for acceptance.");
        if (now > ExpiresAt) throw new DomainException("sanction.expired", "This sanction has expired.");
        Status = SanctionStatus.Accepted;
        AcceptedAt = now;
        AcceptanceIp = ip;
        CoolingOffEndsAt = now + CoolingOffPeriod;
    }

    public void Decline(string reason)
    {
        if (Status != SanctionStatus.Issued) throw new DomainException("sanction.not_open", "This sanction is no longer open.");
        Status = SanctionStatus.Declined;
        DeclineOrRevokeReason = reason;
    }

    public void Expire()
    {
        if (Status == SanctionStatus.Issued) Status = SanctionStatus.Expired;
    }

    public void Revoke(string reason)
    {
        if (Status is SanctionStatus.Issued or SanctionStatus.Accepted)
        {
            Status = SanctionStatus.Revoked;
            DeclineOrRevokeReason = reason;
        }
    }
}
