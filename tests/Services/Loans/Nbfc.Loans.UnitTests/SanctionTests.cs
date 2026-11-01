using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.Loans.Application.Products;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.UnitTests;

public class SanctionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly LoanProduct Personal = ProductService.Defaults().Single(p => p.Code == "PL");
    private static readonly LoanProduct Gold = ProductService.Defaults().Single(p => p.Code == "GL");

    private static LoanApplication PersonalApplication(decimal amount = 300_000) =>
        LoanApplication.Create("LA-2026-000001", Guid.NewGuid(), Personal, amount, 36, RepaymentType.Emi, "Renovation",
            new ApplicantDetails { EmploymentType = EmploymentType.Salaried, MonthlyIncome = 90_000 }, Now, "test");

    [Fact]
    public void Key_fact_statement_figures_are_consistent()
    {
        var s = Sanction.Issue(PersonalApplication(), Personal, "SN-1", 300_000, 14.5m, 36, null, Now, TimeSpan.FromDays(30));

        s.ProcessingFee.ShouldBe(6_000m);                       // 2% of 3,00,000
        s.GstOnFee.ShouldBe(1_080m);                            // 18% GST on the fee
        s.NetDisbursalAmount.ShouldBe(300_000m - 6_000m - 1_080m);
        s.TotalRepayable.ShouldBe(300_000m + s.TotalInterest);
        s.Apr.ShouldBeGreaterThan(s.InterestRateAnnual);        // fees push APR above the nominal rate
        s.ExpiresAt.ShouldBe(Now.AddDays(30));
    }

    [Fact]
    public void Sanction_cannot_exceed_the_requested_amount()
    {
        Should.Throw<DomainException>(() =>
            Sanction.Issue(PersonalApplication(200_000), Personal, "SN-1", 250_000, 14m, 36, null, Now, TimeSpan.FromDays(30)));
    }

    [Fact]
    public void Accepting_starts_the_cooling_off_period_and_cannot_happen_twice()
    {
        var s = Sanction.Issue(PersonalApplication(), Personal, "SN-1", 300_000, 14m, 36, null, Now, TimeSpan.FromDays(30));
        s.Accept(Now.AddDays(1), "10.0.0.1");

        s.CoolingOffEndsAt.ShouldBe(Now.AddDays(4));
        Should.Throw<DomainException>(() => s.Accept(Now.AddDays(2), null));
    }

    [Fact]
    public void Product_rules_reject_out_of_range_requests()
    {
        Should.Throw<DomainException>(() => PersonalApplication(10_000)).Code.ShouldBe("application.amount_out_of_range");
    }

    [Fact]
    public void Gold_loan_cannot_be_submitted_before_branch_valuation()
    {
        var app = LoanApplication.Create("LA-2", Guid.NewGuid(), Gold, 50_000, 6, RepaymentType.Bullet, "Working capital",
            new ApplicantDetails { EmploymentType = EmploymentType.SelfEmployed }, Now, "test");

        Should.Throw<DomainException>(() => app.Submit(Now, "test")).Code.ShouldBe("application.gold_not_valued");

        app.RecordGoldValuation([GoldItem.Create(GoldItemType.Chain, 1, 20m, 18m, 22m)], 7_000m, "GP-1", "BLR01", Guid.NewGuid(), Now);
        app.GoldPledge!.ValuationAmount.ShouldBe(126_000m); // 18 g × ₹7,000 × 22/22
        app.Submit(Now, "test");
        app.Status.ShouldBe(ApplicationStatus.Submitted);
    }
}
