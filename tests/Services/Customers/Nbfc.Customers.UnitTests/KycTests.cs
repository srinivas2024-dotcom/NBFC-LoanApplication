using Nbfc.Customers.Application.Profiles;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.UnitTests;

public class KycTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 0, 0, 0, TimeSpan.Zero);
    private static CheckOutcome Outcome(CheckStatus s) => new(s, "mock", "ref", null, s.ToString());

    [Fact]
    public void All_passed_checks_verify_the_case()
    {
        var k = KycCase.Start(Guid.NewGuid(), Guid.NewGuid(), KycTrigger.Saga, Now);
        k.Record(KycCheckType.Pan, Outcome(CheckStatus.Passed), Now);
        k.Record(KycCheckType.Aadhaar, Outcome(CheckStatus.Passed), Now);
        k.Conclude(Now);
        k.Status.ShouldBe(KycCaseStatus.Verified);
    }

    [Fact]
    public void Inconclusive_check_goes_to_manual_review_and_officer_can_decide()
    {
        var k = KycCase.Start(Guid.NewGuid(), null, KycTrigger.Customer, Now);
        k.Record(KycCheckType.NameMatch, Outcome(CheckStatus.Inconclusive), Now);
        k.Conclude(Now);
        k.Status.ShouldBe(KycCaseStatus.ManualReview);

        k.Decide(approve: true, "Name verified against PAN card copy", Guid.NewGuid(), Now);
        k.Status.ShouldBe(KycCaseStatus.Verified);
    }

    [Fact]
    public void Any_failed_check_rejects_even_with_inconclusive_ones()
    {
        var k = KycCase.Start(Guid.NewGuid(), null, KycTrigger.Customer, Now);
        k.Record(KycCheckType.NameMatch, Outcome(CheckStatus.Inconclusive), Now);
        k.Record(KycCheckType.Pan, Outcome(CheckStatus.Failed), Now);
        k.Conclude(Now);
        k.Status.ShouldBe(KycCaseStatus.Rejected);
    }

    [Theory]
    [InlineData("RAVI KUMAR SHARMA", "Ravi Kumar Sharma", 1.0)]
    [InlineData("R K SHARMA", "Ravi Kumar Sharma", 1.0)]
    [InlineData("RAVI SHARMA", "Ravi Kumar Sharma", 0.67)]
    [InlineData("SURESH IYER", "Ravi Kumar Sharma", 0.0)]
    public void Name_match_tolerates_initials_and_order(string atBank, string declared, double expected)
    {
        NameMatch.Score(atBank, declared).ShouldBe((decimal)expected);
    }
}
