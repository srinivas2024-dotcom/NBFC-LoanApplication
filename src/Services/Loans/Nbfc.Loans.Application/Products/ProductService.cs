using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application.Products;

public sealed record SaveProductCommand(
    string Code, string Name, ProductType ProductType, decimal MinAmount, decimal MaxAmount, int MinTenureMonths, int MaxTenureMonths,
    decimal MinRateAnnual, decimal MaxRateAnnual, decimal ProcessingFeePct, decimal ProcessingFeeMin, decimal? MaxFoirPct,
    decimal? MaxLtvPct, IReadOnlyList<RepaymentType> RepaymentTypes, bool IsActive);

public sealed record EmiQuote(decimal Amount, decimal InterestRate, int TenureMonths, decimal Emi, decimal TotalInterest, decimal TotalRepayable);

public sealed class ProductService(ILoansDbContext db)
{
    public async Task<IReadOnlyList<ProductDto>> ListAsync(bool includeInactive, CancellationToken ct) =>
        (await db.Products.AsNoTracking().Where(p => includeInactive || p.IsActive).OrderBy(p => p.Code).ToListAsync(ct))
        .Select(ProductDto.From).ToList();

    public async Task<Result<ProductDto>> CreateAsync(SaveProductCommand c, CancellationToken ct)
    {
        if (await db.Products.AnyAsync(p => p.Code == c.Code.ToUpperInvariant(), ct))
            return Error.Conflict("product.code_taken", $"Product code {c.Code} already exists.");
        var p = LoanProduct.Create(c.Code, c.Name, c.ProductType, c.MinAmount, c.MaxAmount, c.MinTenureMonths, c.MaxTenureMonths,
            c.MinRateAnnual, c.MaxRateAnnual, c.ProcessingFeePct, c.ProcessingFeeMin, c.MaxFoirPct, c.MaxLtvPct, c.RepaymentTypes);
        db.Products.Add(p);
        await db.SaveChangesAsync(ct);
        return ProductDto.From(p);
    }

    public async Task<Result<ProductDto>> UpdateAsync(string code, SaveProductCommand c, CancellationToken ct)
    {
        var p = await db.Products.SingleOrDefaultAsync(x => x.Code == code.ToUpperInvariant(), ct);
        if (p is null) return Error.NotFound("Product");
        p.Update(c.Name, c.MinAmount, c.MaxAmount, c.MinTenureMonths, c.MaxTenureMonths, c.MinRateAnnual, c.MaxRateAnnual,
            c.ProcessingFeePct, c.ProcessingFeeMin, c.MaxFoirPct, c.MaxLtvPct, c.RepaymentTypes, c.IsActive);
        await db.SaveChangesAsync(ct);
        return ProductDto.From(p);
    }

    /// <summary>Indicative EMI for the application form (final rate is set at underwriting).</summary>
    public static Result<EmiQuote> Quote(decimal amount, decimal rate, int tenure)
    {
        if (amount <= 0 || rate <= 0 || tenure <= 0) return Error.Validation("quote.invalid", "Amount, rate and tenure must be positive.");
        var schedule = LoanMath.Schedule(amount, rate, tenure, DateOnly.FromDateTime(DateTime.UtcNow), RepaymentType.Emi);
        return new EmiQuote(amount, rate, tenure, schedule[0].Amount, schedule.Sum(i => i.Interest), schedule.Sum(i => i.Amount));
    }

    public static IEnumerable<LoanProduct> Defaults() =>
    [
        LoanProduct.Create("PL", "Personal Loan", ProductType.Personal, 50_000, 2_500_000, 12, 60, 11.5m, 24m, 2m, 1_999, 50, null, [RepaymentType.Emi]),
        LoanProduct.Create("BL", "Business Loan", ProductType.Business, 100_000, 5_000_000, 12, 60, 14m, 26m, 2.5m, 4_999, 60, null, [RepaymentType.Emi]),
        LoanProduct.Create("GL", "Gold Loan", ProductType.Gold, 10_000, 2_500_000, 3, 12, 9.5m, 18m, 0.5m, 299, null, 75, [RepaymentType.Emi, RepaymentType.Bullet]),
    ];
}
