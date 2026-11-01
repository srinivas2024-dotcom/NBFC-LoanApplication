using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Disbursements.Domain;

public enum LoanAccountStatus { Created, Active, Cancelled, Closed }
public enum InstallmentStatus { Due, Paid, Overdue }

public sealed class LoanAccount : AuditableEntity
{
    /// <summary>EMIs fall on the 5th. Loans disbursed after the 20th start the month after next.</summary>
    public const int EmiDayOfMonth = 5;

    private readonly List<RepaymentSchedule> _schedules = [];

    private LoanAccount() { }

    public string LoanAccountNumber { get; private set; } = "";
    public Guid ApplicationId { get; private set; }
    public string ApplicationNumber { get; private set; } = "";
    public Guid CustomerId { get; private set; }
    public string ProductCode { get; private set; } = "";
    public decimal Principal { get; private set; }
    public decimal InterestRateAnnual { get; private set; }
    public int TenureMonths { get; private set; }
    public RepaymentType RepaymentType { get; private set; }
    public decimal InstallmentAmount { get; private set; }
    public decimal ProcessingFeeDeducted { get; private set; }
    public decimal NetDisbursedAmount { get; private set; }
    public LoanAccountStatus Status { get; private set; } = LoanAccountStatus.Created;
    public DateTimeOffset? DisbursedAt { get; private set; }
    public DateOnly? FirstDueDate { get; private set; }
    public DateOnly? MaturityDate { get; private set; }
    public IReadOnlyList<RepaymentSchedule> Schedules => _schedules;

    public static LoanAccount Open(string number, Guid applicationId, string applicationNumber, Guid customerId, string productCode,
        decimal principal, decimal rate, int tenure, RepaymentType type, decimal fee, decimal net) => new()
    {
        LoanAccountNumber = number,
        ApplicationId = applicationId,
        ApplicationNumber = applicationNumber,
        CustomerId = customerId,
        ProductCode = productCode,
        Principal = principal,
        InterestRateAnnual = rate,
        TenureMonths = tenure,
        RepaymentType = type,
        ProcessingFeeDeducted = fee,
        NetDisbursedAmount = net,
    };

    /// <summary>Called in the same transaction that records the successful payout, so a disbursed loan always has a schedule.</summary>
    public RepaymentSchedule Activate(DateTimeOffset disbursedAt)
    {
        if (Status != LoanAccountStatus.Created) throw new DomainException("loan_account.state", "Loan account already activated or cancelled.");

        var date = DateOnly.FromDateTime(disbursedAt.UtcDateTime);
        var first = new DateOnly(date.Year, date.Month, EmiDayOfMonth).AddMonths(date.Day > 20 ? 2 : 1);
        var rows = LoanMath.Schedule(Principal, InterestRateAnnual, TenureMonths, first, RepaymentType);
        var schedule = RepaymentSchedule.Generate(Id, 1, RepaymentType, rows, disbursedAt);
        _schedules.Add(schedule);

        Status = LoanAccountStatus.Active;
        DisbursedAt = disbursedAt;
        FirstDueDate = first;
        MaturityDate = rows[^1].DueDate;
        InstallmentAmount = rows[0].Amount;
        return schedule;
    }

    public void Cancel()
    {
        if (Status == LoanAccountStatus.Created) Status = LoanAccountStatus.Cancelled;
    }
}

public sealed class RepaymentSchedule : Entity
{
    private readonly List<ScheduleInstallment> _installments = [];

    private RepaymentSchedule() { }

    public Guid LoanAccountId { get; private set; }
    public int Version { get; private set; }
    public RepaymentType Method { get; private set; }
    public decimal TotalPrincipal { get; private set; }
    public decimal TotalInterest { get; private set; }
    public decimal TotalAmount { get; private set; }
    public bool IsCurrent { get; private set; }
    public DateTimeOffset GeneratedAt { get; private set; }
    public IReadOnlyList<ScheduleInstallment> Installments => _installments;

    internal static RepaymentSchedule Generate(Guid loanAccountId, int version, RepaymentType method, IReadOnlyList<Installment> rows, DateTimeOffset now)
    {
        var s = new RepaymentSchedule
        {
            LoanAccountId = loanAccountId,
            Version = version,
            Method = method,
            TotalPrincipal = rows.Sum(r => r.Principal),
            TotalInterest = rows.Sum(r => r.Interest),
            TotalAmount = rows.Sum(r => r.Amount),
            IsCurrent = true,
            GeneratedAt = now,
        };
        s._installments.AddRange(rows.Select(r => ScheduleInstallment.From(s.Id, r)));
        return s;
    }
}

public sealed class ScheduleInstallment : Entity
{
    private ScheduleInstallment() { }

    public Guid ScheduleId { get; private set; }
    public int InstallmentNo { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal OpeningBalance { get; private set; }
    public decimal PrincipalComponent { get; private set; }
    public decimal InterestComponent { get; private set; }
    public decimal InstallmentAmount { get; private set; }
    public decimal ClosingBalance { get; private set; }
    public InstallmentStatus Status { get; private set; } = InstallmentStatus.Due;

    internal static ScheduleInstallment From(Guid scheduleId, Installment r) => new()
    {
        ScheduleId = scheduleId,
        InstallmentNo = r.Number,
        DueDate = r.DueDate,
        OpeningBalance = r.OpeningBalance,
        PrincipalComponent = r.Principal,
        InterestComponent = r.Interest,
        InstallmentAmount = r.Amount,
        ClosingBalance = r.ClosingBalance,
    };
}
