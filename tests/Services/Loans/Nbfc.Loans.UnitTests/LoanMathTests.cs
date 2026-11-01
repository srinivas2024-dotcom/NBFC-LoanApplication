using Nbfc.BuildingBlocks.Domain.Finance;

namespace Nbfc.Loans.UnitTests;

public class LoanMathTests
{
    [Fact]
    public void Emi_matches_the_standard_reducing_balance_value()
    {
        // ₹1,00,000 at 12% p.a. for 12 months is the textbook ₹8,884.88.
        LoanMath.Emi(100_000m, 12m, 12).ShouldBe(8_884.88m);
    }

    [Theory]
    [InlineData(300_000, 14.5, 36)]
    [InlineData(50_000, 11.5, 12)]
    [InlineData(2_500_000, 24, 60)]
    public void Emi_schedule_repays_exactly_the_principal(decimal principal, decimal rate, int months)
    {
        var schedule = LoanMath.Schedule(principal, rate, months, new DateOnly(2026, 12, 5), RepaymentType.Emi);

        schedule.Count.ShouldBe(months);
        schedule.Sum(i => i.Principal).ShouldBe(principal);
        schedule[^1].ClosingBalance.ShouldBe(0m);
        schedule.Take(months - 1).Select(i => i.Amount).Distinct().Count().ShouldBe(1); // equal EMIs; last absorbs rounding
        schedule[1].DueDate.ShouldBe(new DateOnly(2027, 1, 5));
    }

    [Fact]
    public void Bullet_schedule_pays_interest_monthly_and_principal_at_maturity()
    {
        var schedule = LoanMath.Schedule(100_000m, 12m, 6, new DateOnly(2027, 1, 5), RepaymentType.Bullet);

        schedule.Take(5).ShouldAllBe(i => i.Principal == 0 && i.Interest == 1_000m);
        schedule[^1].Principal.ShouldBe(100_000m);
        schedule[^1].ClosingBalance.ShouldBe(0m);
    }

    [Fact]
    public void Apr_equals_the_nominal_rate_when_there_are_no_fees()
    {
        var schedule = LoanMath.Schedule(100_000m, 12m, 12, new DateOnly(2027, 1, 5), RepaymentType.Emi);
        LoanMath.Apr(100_000m, schedule).ShouldBe(12m, tolerance: 0.01m);
    }

    [Fact]
    public void Apr_is_higher_than_the_nominal_rate_when_fees_are_deducted()
    {
        var schedule = LoanMath.Schedule(100_000m, 12m, 12, new DateOnly(2027, 1, 5), RepaymentType.Emi);
        LoanMath.Apr(97_640m, schedule).ShouldBeGreaterThan(16m); // 2% fee + 18% GST on a 1-year loan
    }
}
