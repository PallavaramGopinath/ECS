namespace Infin8.Coapp.Dto;

public record InterestBalance(string Product, decimal Account, decimal Member, string Head,
    decimal Opening, decimal Earned, decimal Adjusted, decimal Settled, decimal Ledger,
    decimal Due, decimal Unreleased, decimal Overdue = 0, decimal Projected = 0, string? Warning = null)
{
    public decimal Closing => Opening + Earned + Adjusted - Settled;
    public decimal Difference => Ledger - Closing;
    public decimal Credit => Math.Max(0,-Ledger);
    public bool Balanced => Warning == null && Difference == 0 && Closing == Due + Unreleased
        && Overdue >= 0 && Overdue <= Due && Unreleased >= 0;
}

public record InterestDay(decimal Payable, decimal Receivable, decimal PayablePenal, decimal ReceivablePenal,
    decimal PayableCorrection, decimal ReceivableCorrection, DateOnly Cutoff);
public record AnnualLoanHead(string Head, decimal Opening, decimal Earned, decimal Adjusted, decimal Paid, decimal Closing);
public record AnnualInterest(DateTime Through, List<AnnualLoanHead> Loans, int Terms, int Members, decimal ClosingUnpaid);
public record InterestReview(List<InterestBalance> Loans, InterestDay? Day, AnnualInterest? Annual);
public record LaterMemberPayment(decimal Member, int Scheme, DateTime Date, decimal Voucher, decimal Paid);

public static class DepositBalances
{
    // A null member collection identifies the pre-cutover payload, even for an empty year.
    public static IEnumerable<InterestBalance> Balances(this DepositSchedule schedule)
    {
        if (schedule.MemberDeposits == null) yield break;
        foreach (var x in schedule.Lines)
            yield return new(x.Type switch { "R"=>"RD","F"=>"FD","C"=>"CC",_=>x.Type },x.Id,x.Member,"ordinary",
                x.OpeningUnpaid!.Value,x.PeriodEarnings!.Value,x.Adjustments!.Value,x.PeriodPaid!.Value,
                x.Recorded,x.Payable!.Value,x.Unreleased!.Value,Warning:x.Warning);
        foreach (var x in schedule.MemberDeposits)
            yield return new("D",x.Scheme,x.Member,"ordinary",x.OpeningUnpaid,x.Earnings,x.Adjustments,x.Paid,
                x.ClosingUnpaid,x.Due,x.Unreleased);
    }
}
