using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

/// <summary>Loads the same dated balances and accrual for sanction preview, save and disbursement.</summary>
internal static class EcsSanctionLoanDues
{
    internal static async Task<List<EcsLoanBalanceVM>> LoadAsync(IUnitOfWork unit, decimal memId,
        DateTime date, string brCode)
    {
        var loans = await unit.EcsLoanSanction.GetLoanBalancesAsync(memId, date, brCode);
        if (loans.Count == 0) return loans;
        var ids = loans.Select(l => l.Loan_Id).ToList();
        var rows = (await unit.EcsLoanRecovery.GetLoanTrnRowsAsync(ids, brCode, date))
            .GroupBy(t => t.Loan_Id).ToDictionary(g => g.Key, g => g.ToList());
        var rates = (await unit.EcsLoanRecovery.GetRoiRowsAsync(ids, brCode, date))
            .GroupBy(r => r.Loan_Id).ToDictionary(g => g.Key,
                g => (IReadOnlyCollection<EcsRateEvent>)g.Select(r => new EcsRateEvent(r.Roi_Wef, r.Roi, r.Pi)).ToList());
        foreach (var loan in loans)
        {
            if (!rows.TryGetValue(loan.Loan_Id, out var trns)) continue;
            var dues = new EcsLoanRecoveryLoanVM
            {
                Roi = loan.Roi, Pi = loan.Pi,
                Int_Application = loan.Int_Application, PI_Application = loan.PI_Application
            };
            EcsLoanDuesCalculator.FillBalances(dues, trns,
                rates.GetValueOrDefault(loan.Loan_Id) ?? Array.Empty<EcsRateEvent>(), date.Date);
            loan.PrlOS = dues.PrlOutstanding;
            loan.PrlOD = dues.PrlOverdue;
            loan.IntOS = Math.Round(dues.IntOverdue + dues.IntNow, 2);
            loan.PIBal = Math.Round(dues.PIOverdue + dues.PINow, 2);
            loan.IntCalc = dues.IntNow;
            loan.PICalc = dues.PINow;
            loan.Roi = dues.CurrentRoi;
            loan.Pi = dues.CurrentPi;
        }
        return loans.Where(l => l.PrlOS > 0 || l.IntOS > 0 || l.PIBal > 0).ToList();
    }
}
