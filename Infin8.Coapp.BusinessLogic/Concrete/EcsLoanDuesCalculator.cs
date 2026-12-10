using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.BusinessLogic;

/// <summary>Shared, read-only loan balances and daily accrual for receipts and sanction recoveries.</summary>
public static class EcsLoanDuesCalculator
{
    private const double Tolerance = 0.005;
    private static double R2(double value) => Math.Round(value, 2);
    /// <summary>Spec 11 §4.1 balances and §6 accrual for one loan, from its loan_trn rows.</summary>
    public static void FillBalances(EcsLoanRecoveryLoanVM loan, List<Loan_Trn> rows, IReadOnlyCollection<EcsRateEvent> rates,
        DateTime appDate)
    {
        double disb = rows.Sum(t => t.Disb_Amt);
        double dem = rows.Sum(t => t.Prl_Dem);
        double prlColl = rows.Sum(t => t.PrlColl_Amt);
        double intCalc = rows.Sum(t => t.IntCalc_Amt);
        double intColl = rows.Sum(t => t.IntColl_Amt);
        double piCalc = rows.Sum(t => t.PICalc_Amt);
        double piColl = rows.Sum(t => t.PIColl_Amt);

        loan.TotalDisbursed = R2(disb);
        loan.TotalPrlDemand = R2(dem);
        loan.TotalPrlCollection = R2(prlColl);
        loan.PrlOutstanding = R2(Math.Max(0, disb - prlColl));
        loan.PrlOverdue = R2(Math.Max(0, dem - prlColl));   // negative = advance principal → 0
        loan.PrincipalPendingFrom = GetPrincipalPendingFrom(rows, loan.PrlOverdue);
        loan.IntOverdue = R2(Math.Max(0, intCalc - intColl));
        loan.PIOverdue = R2(Math.Max(0, piCalc - piColl));

        loan.Disb_Date = rows.Where(t => t.Trn_Status == "I" && t.Disb_Date.HasValue).Min(t => t.Disb_Date)
                         ?? rows.Where(t => t.Disb_Amt > 0).Select(t => (DateTime?)t.Trn_Date).Min();
        loan.LastIntDate = rows.Max(t => t.IntCalc_Date) ?? loan.Disb_Date;
        loan.LastPIDate = rows.Max(t => t.PICalc_Date) ?? loan.Disb_Date;

        var deltas = rows.Select(t => new EcsTrnDelta(t.Trn_Date, t.Disb_Amt, t.Prl_Dem, t.PrlColl_Amt, t.IntCalc_Amt, t.IntColl_Amt)).ToList();

        if (loan.LastIntDate.HasValue)
        {
            var acc = EcsInterestCalculator.Calculate(EcsAccrualHead.Interest, loan.Int_Application, deltas, rates,
                loan.Roi, loan.Pi, loan.LastIntDate.Value, appDate);
            (loan.IntNow, loan.IntFrom, loan.IntTo, loan.IntDays) = (acc.Amount, acc.From, acc.To, acc.Days);
        }
        if (loan.LastPIDate.HasValue)
        {
            var acc = EcsInterestCalculator.Calculate(EcsAccrualHead.Penal, loan.PI_Application, deltas, rates,
                loan.Roi, loan.Pi, loan.LastPIDate.Value, appDate);
            (loan.PINow, loan.PIFrom, loan.PITo, loan.PIDays) = (acc.Amount, acc.From, acc.To, acc.Days);
        }

        (loan.CurrentRoi, loan.CurrentPi) = EcsInterestCalculator.RateOn(rates, loan.Roi, loan.Pi, appDate);

        double interestAndPenal = loan.IntOverdue + loan.IntNow + loan.PIOverdue + loan.PINow;
        loan.Recoverable = R2(loan.PrlOverdue + interestAndPenal);
        loan.ToClose = R2(loan.PrlOutstanding + interestAndPenal);
    }

    private static DateTime? GetPrincipalPendingFrom(List<Loan_Trn> rows, double overdue)
    {
        if (overdue <= 0) return null;

        // Collections cover the oldest demands first, so the remaining balance spans the newest demands.
        foreach (var demand in rows.Where(t => t.Prl_Dem > 0).OrderByDescending(t => t.Due_Date ?? t.Trn_Date))
        {
            overdue -= demand.Prl_Dem;
            if (overdue < Tolerance) return demand.Due_Date ?? demand.Trn_Date;
        }
        return null;
    }

}
