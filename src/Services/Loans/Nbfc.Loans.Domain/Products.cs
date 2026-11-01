using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Loans.Domain;

public enum ProductType { Personal, Business, Gold }

/// <summary>Product rules are data, not code: Admin can change limits without a release.</summary>
public sealed class LoanProduct : AuditableEntity
{
    private LoanProduct() { }

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public ProductType ProductType { get; private set; }
    public bool IsSecured { get; private set; }
    public decimal MinAmount { get; private set; }
    public decimal MaxAmount { get; private set; }
    public int MinTenureMonths { get; private set; }
    public int MaxTenureMonths { get; private set; }
    public decimal MinRateAnnual { get; private set; }
    public decimal MaxRateAnnual { get; private set; }
    public decimal ProcessingFeePct { get; private set; }
    public decimal ProcessingFeeMin { get; private set; }
    public decimal? MaxFoirPct { get; private set; }
    public decimal? MaxLtvPct { get; private set; }
    public string RepaymentTypes { get; private set; } = nameof(RepaymentType.Emi);
    public bool IsActive { get; private set; } = true;

    public IReadOnlyList<RepaymentType> AllowedRepaymentTypes =>
        RepaymentTypes.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<RepaymentType>).ToList();

    public static LoanProduct Create(string code, string name, ProductType type, decimal minAmount, decimal maxAmount,
        int minTenure, int maxTenure, decimal minRate, decimal maxRate, decimal feePct, decimal feeMin,
        decimal? maxFoir, decimal? maxLtv, IEnumerable<RepaymentType> repaymentTypes)
    {
        var p = new LoanProduct { Code = code.ToUpperInvariant(), ProductType = type, IsSecured = type == ProductType.Gold };
        p.Update(name, minAmount, maxAmount, minTenure, maxTenure, minRate, maxRate, feePct, feeMin, maxFoir, maxLtv, repaymentTypes, true);
        return p;
    }

    public void Update(string name, decimal minAmount, decimal maxAmount, int minTenure, int maxTenure, decimal minRate, decimal maxRate,
        decimal feePct, decimal feeMin, decimal? maxFoir, decimal? maxLtv, IEnumerable<RepaymentType> repaymentTypes, bool isActive)
    {
        if (minAmount <= 0 || maxAmount < minAmount) throw new DomainException("product.amount_range", "Invalid amount range.");
        if (minTenure <= 0 || maxTenure < minTenure) throw new DomainException("product.tenure_range", "Invalid tenure range.");
        if (minRate <= 0 || maxRate < minRate || maxRate > 36) throw new DomainException("product.rate_range", "Invalid interest rate range.");
        if (ProductType == ProductType.Gold && maxLtv is null or > 75)
            throw new DomainException("product.ltv", "Gold loans must have a maximum LTV of at most 75% (RBI).");
        var types = repaymentTypes.Distinct().ToList();
        if (types.Count == 0) throw new DomainException("product.repayment", "At least one repayment type is required.");

        Name = name.Trim();
        MinAmount = minAmount;
        MaxAmount = maxAmount;
        MinTenureMonths = minTenure;
        MaxTenureMonths = maxTenure;
        MinRateAnnual = minRate;
        MaxRateAnnual = maxRate;
        ProcessingFeePct = feePct;
        ProcessingFeeMin = feeMin;
        MaxFoirPct = maxFoir;
        MaxLtvPct = maxLtv;
        RepaymentTypes = string.Join(',', types);
        IsActive = isActive;
    }

    public void EnsureEligible(decimal amount, int tenureMonths, RepaymentType repaymentType)
    {
        if (!IsActive) throw new DomainException("product.inactive", $"{Name} is not currently offered.");
        if (amount < MinAmount || amount > MaxAmount)
            throw new DomainException("application.amount_out_of_range", $"{Name} amount must be between ₹{MinAmount:N0} and ₹{MaxAmount:N0}.");
        if (tenureMonths < MinTenureMonths || tenureMonths > MaxTenureMonths)
            throw new DomainException("application.tenure_out_of_range", $"{Name} tenure must be {MinTenureMonths}–{MaxTenureMonths} months.");
        if (!AllowedRepaymentTypes.Contains(repaymentType))
            throw new DomainException("application.repayment_type", $"{Name} does not allow {repaymentType} repayment.");
    }

    public decimal ProcessingFeeFor(decimal amount) => Math.Round(Math.Max(amount * ProcessingFeePct / 100m, ProcessingFeeMin), 2);
}
