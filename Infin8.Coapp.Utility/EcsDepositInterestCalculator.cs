using Infin8.Coapp.Models;
namespace Infin8.Coapp.Utility;

public record InterestPeriod(DateTime Due, decimal Amount);

/// Dates are exclusive for earning interest, inclusive for selecting payable periods.
public sealed class EcsDepositInterestCalculator(TermDeposit_Master account, string type, bool legacy,
    decimal calculated, decimal received, DateTime? applied)
{
    private readonly DateTime start = account.ValueDate.Date;
    private readonly DateTime maturity = account.MaturityDate.Date;
    private readonly decimal principal = (decimal)account.DepositAmount;
    private readonly decimal rate = (decimal)account.RateOfInterest;
    private readonly int frequency = account.InterestPayableFrequency;
    private decimal Maximum => Math.Max(0, (decimal)account.MaturityAmount - principal);
    private bool Periodic => type == "F" && frequency is 1 or 3 or 6 or 12 && account.PeriodInMonths > 0;
    private static decimal Round(decimal n) => Math.Round(n, MidpointRounding.AwayFromZero);
    private decimal Daily(int days) => principal * rate * days / 36500m;

    public List<InterestPeriod> Due(DateTime day)
    {
        List<InterestPeriod> periods = [];
        if (type == "R") return periods;
        var from = applied?.Date ?? start;
        var remaining = Maximum - calculated;
        if (Periodic)
        {
            var previous = start;
            decimal full = Round(principal * rate * frequency / (account.IsDiscountRate ? 1200 + rate : 1200));
            for (int i = frequency; i <= account.PeriodInMonths; i += frequency)
            {
                var due = EcsRdReceiptAppropriator.AddMonthsKeepEnd(start, i);
                if (due > day.Date || due >= maturity) break;
                if (due > from)
                {
                    var amount = full;
                    if (from > previous)
                    {
                        var already = Math.Max(0, calculated - full * (i / frequency - 1));
                        amount = Math.Min(full - already, Round(Daily((due - from).Days)));
                    }
                    amount = Math.Min(amount, remaining);
                    if (amount > 0) periods.Add(new(due, amount));
                    remaining -= Math.Max(0, amount);
                }
                previous = due;
            }
        }
        if (day.Date >= maturity && from < maturity && remaining > 0)
            periods.Add(new(maturity, remaining));
        return periods;
    }

    public decimal Earned(DateTime cutoff)
    {
        var end = cutoff.Date < maturity ? cutoff.Date : maturity;
        if (end <= start) return 0;
        if (type == "R")
        {
            if (end == maturity && received >= principal * account.PeriodInMonths)
                return Math.Max(0, (decimal)account.MaturityAmount - received);
            int n = Math.Min(account.PeriodInMonths, Math.Min(EcsRdRefundCalculator.CompletedMonths(start, end),
                EcsRdReceiptAppropriator.InstalmentCount((double)received, account.DepositAmount)));
            return (decimal)EcsRdRefundCalculator.SimpleInterest(account.DepositAmount, n, account.RateOfInterest);
        }
        if (end == maturity) return Maximum;
        if (Periodic)
        {
            var due = Due(end);
            var boundary = due.LastOrDefault()?.Due ?? applied?.Date ?? start;
            return Math.Min(Maximum, calculated + due.Sum(x => x.Amount) + Round(Daily(Math.Max(0,(end-boundary).Days))));
        }
        return Math.Min(Maximum, Cumulative(principal, rate, start, end,
            account.PeriodInMonths > 0 ? account.CompoundFrequency : 0, legacy));
    }

    public static decimal Cumulative(decimal principal, decimal rate, DateTime start, DateTime end, int c, bool legacy)
    {
        return Round(CumulativeExact(principal,rate,start,end,c,legacy));
    }

    public static decimal CumulativeExact(decimal principal, decimal rate, DateTime start, DateTime end, int c, bool legacy)
    {
        if (end.Date <= start.Date) return 0;
        var balance = principal;
        var last = start.Date;
        if (c is 1 or 3 or 6 or 12)
        {
            int months = EcsRdRefundCalculator.CompletedMonths(start, end);
            if (legacy && c == 1) months = months / 12 * 12;
            int periods = months / c;
            for (int i = 0; i < periods; i++) balance *= 1 + rate * c / 1200m;
            last = EcsRdReceiptAppropriator.AddMonthsKeepEnd(start.Date, periods * c);
        }
        return balance - principal + balance * rate * (end.Date - last).Days / 36500m;
    }
}
