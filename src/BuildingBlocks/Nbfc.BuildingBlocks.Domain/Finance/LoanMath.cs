namespace Nbfc.BuildingBlocks.Domain.Finance;

public enum RepaymentType { Emi, Bullet }

public sealed record Installment(
    int Number,
    DateOnly DueDate,
    decimal OpeningBalance,
    decimal Principal,
    decimal Interest,
    decimal Amount,
    decimal ClosingBalance);

/// <summary>Reducing-balance loan arithmetic. Amounts are INR rounded to the paisa.</summary>
public static class LoanMath
{
    public static decimal MonthlyRate(decimal annualRatePercent) => annualRatePercent / 100m / 12m;

    /// <summary>EMI = P·r·(1+r)^n / ((1+r)^n − 1).</summary>
    public static decimal Emi(decimal principal, decimal annualRatePercent, int months)
    {
        if (principal <= 0 || months <= 0) throw new ArgumentOutOfRangeException(nameof(principal));
        var r = (double)MonthlyRate(annualRatePercent);
        if (r == 0) return Math.Round(principal / months, 2);
        var factor = Math.Pow(1 + r, months);
        return Math.Round((decimal)((double)principal * r * factor / (factor - 1)), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Monthly schedule. The final instalment absorbs rounding so the balance closes at exactly zero.</summary>
    public static IReadOnlyList<Installment> Schedule(
        decimal principal, decimal annualRatePercent, int months, DateOnly firstDueDate, RepaymentType type)
    {
        var r = MonthlyRate(annualRatePercent);
        var rows = new List<Installment>(months);
        var balance = principal;
        var emi = type == RepaymentType.Emi ? Emi(principal, annualRatePercent, months) : 0m;

        for (var n = 1; n <= months; n++)
        {
            var interest = Math.Round(balance * r, 2, MidpointRounding.AwayFromZero);
            var principalPart = type == RepaymentType.Bullet
                ? (n == months ? balance : 0m)
                : (n == months ? balance : emi - interest);
            var amount = principalPart + interest;
            var closing = balance - principalPart;
            rows.Add(new Installment(n, firstDueDate.AddMonths(n - 1), balance, principalPart, interest, amount, closing));
            balance = closing;
        }

        return rows;
    }

    /// <summary>
    /// Annual Percentage Rate for the Key Fact Statement: the yearly rate at which the cash the borrower
    /// actually receives equals the present value of everything they repay (RBI digital lending directions).
    /// </summary>
    public static decimal Apr(decimal netDisbursed, IReadOnlyList<Installment> schedule)
    {
        double low = 0, high = 1; // monthly rate bounds (0%–1200% p.a.)
        for (var i = 0; i < 200; i++)
        {
            var mid = (low + high) / 2;
            var pv = schedule.Sum(x => (double)x.Amount / Math.Pow(1 + mid, x.Number));
            if (pv > (double)netDisbursed) low = mid; else high = mid;
        }
        return Math.Round((decimal)(low * 12 * 100), 4);
    }
}
