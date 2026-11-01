using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.Credit.Domain;

namespace Nbfc.Credit.UnitTests;

public class ScorecardTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 0, 0, 0, TimeSpan.Zero);

    private static BureauReport Bureau(int? score, int maxDpd = 0, bool writeOff = false) =>
        BureauReport.Create(Guid.NewGuid(), Guid.NewGuid(), Domain.Bureau.Cibil, "ref", score, 2, 100_000, 0, maxDpd, 1, writeOff, [], Now);

    private static AssessmentInput Personal(decimal amount = 300_000, decimal income = 95_000, decimal obligations = 8_000) =>
        new("PL", amount, 36, RepaymentType.Emi, "Salaried", income, obligations, null, null, 11.5m, 24m, 50m, null);

    [Fact]
    public void Strong_salaried_applicant_is_eligible_with_grade_A_pricing()
    {
        var r = Scorecard.Evaluate(Personal(), Bureau(790));

        r.Outcome.ShouldBe(AssessmentOutcome.Eligible);
        r.RiskGrade.ShouldBe("A");
        r.RecommendedRate.ShouldBe(11.5m);
        r.EligibleAmount.ShouldBe(300_000m);
        r.FoirPct!.Value.ShouldBeLessThan(50m);
    }

    [Fact]
    public void Low_bureau_score_is_ineligible_for_unsecured_loans()
    {
        Scorecard.Evaluate(Personal(), Bureau(560)).Outcome.ShouldBe(AssessmentOutcome.Ineligible);
    }

    [Fact]
    public void Mid_band_score_is_referred_to_an_underwriter_at_a_higher_rate()
    {
        var r = Scorecard.Evaluate(Personal(), Bureau(660));
        r.Outcome.ShouldBe(AssessmentOutcome.Refer);
        r.RiskGrade.ShouldBe("D");
        r.RecommendedRate.ShouldBeGreaterThan(18m);
    }

    [Fact]
    public void High_obligations_reduce_the_eligible_amount_and_refer()
    {
        var r = Scorecard.Evaluate(Personal(amount: 1_000_000, income: 60_000, obligations: 15_000), Bureau(760));
        r.EligibleAmount.ShouldBeLessThan(1_000_000m);
        r.Outcome.ShouldNotBe(AssessmentOutcome.Eligible);
    }

    [Fact]
    public void Gold_loan_above_75_percent_ltv_is_ineligible()
    {
        var gold = new AssessmentInput("GL", 100_000, 6, RepaymentType.Bullet, "SelfEmployed", 0, 0, null, 120_000, 9.5m, 18m, null, 75);
        var r = Scorecard.Evaluate(gold, Bureau(null));
        r.LtvPct.ShouldBe(83.33m);
        r.Outcome.ShouldBe(AssessmentOutcome.Ineligible);
    }

    [Fact]
    public void Gold_loan_within_ltv_is_eligible_even_without_bureau_history()
    {
        var gold = new AssessmentInput("GL", 80_000, 6, RepaymentType.Bullet, "SelfEmployed", 0, 0, null, 120_000, 9.5m, 18m, null, 75);
        Scorecard.Evaluate(gold, Bureau(null)).Outcome.ShouldBe(AssessmentOutcome.Eligible);
    }

    [Fact]
    public void Exposure_reserve_is_limited_and_release_restores_headroom()
    {
        var exposure = CustomerExposure.Open(Guid.NewGuid());
        var app = Guid.NewGuid();

        exposure.Reserve(app, 4_000_000, Now);
        Should.Throw<DomainException>(() => exposure.Reserve(Guid.NewGuid(), 2_000_000, Now)).Code.ShouldBe("exposure.limit");

        exposure.Release(app, 4_000_000, Now);
        exposure.Available.ShouldBe(CustomerExposure.DefaultLimit);
    }
}
