using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Loans.Domain;

public enum ApplicationStatus
{
    Draft, Submitted, KycPending, KycManualReview, CreditCheckPending, UnderReview,
    Sanctioned, DisbursementPending, Disbursed, Rejected, Cancelled,
}

public enum EmploymentType { Salaried, SelfEmployed, Business }
public enum ResidenceType { Owned, Rented, Family, CompanyProvided }

public sealed class ApplicantDetails
{
    public EmploymentType EmploymentType { get; init; }
    public string? EmployerName { get; init; }
    public string? BusinessName { get; init; }
    public int? BusinessVintageMonths { get; init; }
    public string? Gstin { get; init; }
    public decimal MonthlyIncome { get; init; }
    public decimal MonthlyObligations { get; init; }
    public decimal? AnnualTurnover { get; init; }
    public ResidenceType ResidenceType { get; init; }
    public int YearsAtResidence { get; init; }
}

public sealed class LoanApplication : AuditableEntity
{
    private static readonly ApplicationStatus[] Withdrawable = [ApplicationStatus.Draft, ApplicationStatus.Submitted, ApplicationStatus.KycPending];

    private readonly List<ApplicationStatusHistory> _history = [];

    private LoanApplication() { }

    public string ApplicationNumber { get; private set; } = "";
    public Guid CustomerId { get; private set; }
    public Guid ProductId { get; private set; }
    public string ProductCode { get; private set; } = "";
    public ProductType ProductType { get; private set; }
    public decimal RequestedAmount { get; private set; }
    public int TenureMonths { get; private set; }
    public RepaymentType RepaymentType { get; private set; }
    public string Purpose { get; private set; } = "";
    public ApplicationStatus Status { get; private set; } = ApplicationStatus.Draft;
    public string? StatusReason { get; private set; }
    public string Channel { get; private set; } = "Web";
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    // Latest credit view, denormalised for the UI.
    public string? RiskGrade { get; private set; }
    public decimal? EligibleAmount { get; private set; }

    public ApplicantDetails Applicant { get; private set; } = null!;
    public GoldPledge? GoldPledge { get; private set; }
    public IReadOnlyList<ApplicationStatusHistory> History => _history;

    public bool IsClosed => Status is ApplicationStatus.Disbursed or ApplicationStatus.Rejected or ApplicationStatus.Cancelled;

    public static LoanApplication Create(string number, Guid customerId, LoanProduct product, decimal amount, int tenure,
        RepaymentType repaymentType, string purpose, ApplicantDetails applicant, DateTimeOffset now, string actor)
    {
        product.EnsureEligible(amount, tenure, repaymentType);
        if (applicant.MonthlyIncome <= 0 && product.ProductType != ProductType.Gold)
            throw new DomainException("application.income_required", "Monthly income is required.");
        if (product.ProductType == ProductType.Business && applicant.EmploymentType == EmploymentType.Salaried)
            throw new DomainException("application.business_only", "Business loans are for self-employed or business applicants.");

        var app = new LoanApplication
        {
            ApplicationNumber = number,
            CustomerId = customerId,
            ProductId = product.Id,
            ProductCode = product.Code,
            ProductType = product.ProductType,
            RequestedAmount = amount,
            TenureMonths = tenure,
            RepaymentType = repaymentType,
            Purpose = purpose.Trim(),
            Applicant = applicant,
        };
        app._history.Add(ApplicationStatusHistory.Create(app.Id, null, ApplicationStatus.Draft, "Application created", actor, now));
        if (product.ProductType == ProductType.Gold) app.GoldPledge = GoldPledge.Propose(app.Id);
        return app;
    }

    public void Submit(DateTimeOffset now, string actor)
    {
        if (Status != ApplicationStatus.Draft) throw new DomainException("application.not_draft", "Only draft applications can be submitted.");
        if (ProductType == ProductType.Gold && GoldPledge?.Status != GoldPledgeStatus.Valued)
            throw new DomainException("application.gold_not_valued", "Gold must be valued at the branch before submitting.");
        SubmittedAt = now;
        MoveTo(ApplicationStatus.Submitted, "Submitted by customer", actor, now);
    }

    public void Withdraw(DateTimeOffset now, string actor)
    {
        if (!Withdrawable.Contains(Status))
            throw new DomainException("application.cannot_withdraw", "The application can no longer be withdrawn.");
        GoldPledge?.Release(now);
        MoveTo(ApplicationStatus.Cancelled, "Withdrawn by customer", actor, now);
    }

    public void RecordCreditView(string riskGrade, decimal eligibleAmount)
    {
        RiskGrade = riskGrade;
        EligibleAmount = eligibleAmount;
    }

    public void MoveTo(ApplicationStatus status, string? reason, string actor, DateTimeOffset now)
    {
        if (Status == status) return;
        _history.Add(ApplicationStatusHistory.Create(Id, Status, status, reason, actor, now));
        Status = status;
        StatusReason = reason;
        if (IsClosed) ClosedAt = now;
    }

    public void RecordGoldValuation(IEnumerable<GoldItem> items, decimal ratePerGram22K, string packetNumber, string branchCode, Guid officerId, DateTimeOffset now)
    {
        if (ProductType != ProductType.Gold || GoldPledge is null)
            throw new DomainException("application.not_gold", "Gold valuation applies to gold loans only.");
        if (Status != ApplicationStatus.Draft)
            throw new DomainException("application.not_draft", "Gold can only be valued before submission.");
        GoldPledge.Value(items, ratePerGram22K, packetNumber, branchCode, officerId, now);
    }
}

public sealed class ApplicationStatusHistory
{
    private ApplicationStatusHistory() { }

    public long Id { get; private set; }
    public Guid ApplicationId { get; private set; }
    public ApplicationStatus? FromStatus { get; private set; }
    public ApplicationStatus ToStatus { get; private set; }
    public string? Reason { get; private set; }
    public string ChangedBy { get; private set; } = "";
    public DateTimeOffset ChangedAt { get; private set; }

    internal static ApplicationStatusHistory Create(Guid appId, ApplicationStatus? from, ApplicationStatus to, string? reason, string by, DateTimeOffset at) =>
        new() { ApplicationId = appId, FromStatus = from, ToStatus = to, Reason = reason, ChangedBy = by, ChangedAt = at };
}
