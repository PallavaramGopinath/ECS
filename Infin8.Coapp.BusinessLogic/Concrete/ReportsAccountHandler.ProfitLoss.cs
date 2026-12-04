using System.Globalization;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public partial class ReportsAccountHandler
{
    public async Task<ProfitLossStatement?> GetProfitLossStatement(string branch, rptReportAccountObject request)
    {
        var years = await GetBalanceSheetYears(branch);
        var year = years.Find(y => y.Id == request.YrId);
        if (year == null) return null;
        var prior = years.Find(y => y.End == year.Start.AddDays(-1));
        var report = new ProfitLossStatement { Branch = branch, Year = year, PreviousYear = prior };
        var current = await _unitOfWork.Accounts.StatementLedgers(branch, year.Id, year.Start, year.End, profitAndLossOnly: true);
        var previous = prior == null ? [] : await _unitOfWork.Accounts.StatementLedgers(branch, prior.Id, prior.Start, prior.End, profitAndLossOnly: true);
        var priorAmounts = previous.ToDictionary(l => l.LedgerId, l => Math.Round(l.Closing, 2));

        BalanceSheetLine Line(string name, decimal amount, decimal previousAmount) =>
            new("", name, amount, prior == null ? null : previousAmount, true);

        BalanceSheetLine BuildSide(int finalId, List<BalanceSheetLine> rows, string subtotalName)
        {
            var ledgers = current.Where(l => l.FinalId == finalId)
                .OrderBy(l => l.GroupOrder).ThenBy(l => l.GroupId)
                .ThenBy(l => l.LedgerOrder).ThenBy(l => l.LedgerName).ThenBy(l => l.LedgerId)
                .Select(l => new { l.GroupId, l.GroupName, Line = new BalanceSheetLine(
                    string.IsNullOrWhiteSpace(l.LedgerCode) ? l.LedgerId.ToString("0", CultureInfo.InvariantCulture) : l.LedgerCode,
                    l.LedgerName, Math.Round(l.Closing, 2), prior == null ? null : priorAmounts.GetValueOrDefault(l.LedgerId), false) })
                .Where(l => request.ShowZeroBalanceLedgers || l.Line.Current != 0 || l.Line.Previous.GetValueOrDefault() != 0);
            decimal total = 0, previousTotal = 0;
            foreach (var group in ledgers.GroupBy(l => new { l.GroupId, l.GroupName }))
            {
                var amount = group.Sum(l => l.Line.Current);
                var previousAmount = group.Sum(l => l.Line.Previous.GetValueOrDefault());
                total += amount;
                previousTotal += previousAmount;
                rows.Add(Line(group.Key.GroupName, amount, previousAmount) with { Code = group.Key.GroupId.ToString(CultureInfo.InvariantCulture) });
                if (!request.GroupsOnly) rows.AddRange(group.Select(l => l.Line));
            }
            return Line(subtotalName, total, previousTotal);
        }

        var expense = BuildSide(4, report.Expenditure, "Total expenditure (excluding net surplus)");
        var income = BuildSide(3, report.Income, "Total income (excluding net deficit)");
        report.HasLedgers = report.Expenditure.Count + report.Income.Count > 0;
        var net = income.Current - expense.Current;
        var previousNet = (income.Previous - expense.Previous).GetValueOrDefault();
        var surplus = Line("Net Surplus for the Year (carried to Balance Sheet)", Math.Max(0, net), Math.Max(0, previousNet));
        var deficit = Line("Net Deficit for the Year (carried to Balance Sheet)", Math.Max(0, -net), Math.Max(0, -previousNet));
        report.Expenditure.Add(surplus);
        report.Income.Add(deficit);
        report.TotalExpenditure = Line("TOTAL EXPENDITURE", expense.Current + surplus.Current, (expense.Previous + surplus.Previous).GetValueOrDefault());
        report.TotalIncome = Line("TOTAL INCOME", income.Current + deficit.Current, (income.Previous + deficit.Previous).GetValueOrDefault());
        report.Summary = [income, expense, Line("Balance check (Total Expenditure − Total Income)",
            report.TotalExpenditure.Current - report.TotalIncome.Current, (report.TotalExpenditure.Previous - report.TotalIncome.Previous).GetValueOrDefault())];
        return report;
    }
}
