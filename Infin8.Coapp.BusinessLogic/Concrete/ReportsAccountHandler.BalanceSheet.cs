using System.Globalization;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public partial class ReportsAccountHandler
{
    public async Task<List<BalanceSheetYear>> GetBalanceSheetYears(string branch) =>
        (await _unitOfWork.FinYearMaster.GetFinancialYearList(branch))
        .Where(y => y.From_Date.HasValue && y.To_Date.HasValue)
        .OrderByDescending(y => y.From_Date)
        .Select(y => new BalanceSheetYear(y.Yr_Id, y.From_Date!.Value.Date, y.To_Date!.Value.Date)).ToList();

    public async Task<ComparativeBalanceSheet?> GetComparativeBalanceSheet(string branch, rptReportAccountObject request)
    {
        var date = request.ToDate.Date;
        var years = await GetBalanceSheetYears(branch);
        var year = years.Find(y => y.Id == request.YrId && y.Start <= date && date <= y.End);
        if (year == null) return null;

        var report = new ComparativeBalanceSheet { Branch = branch, AsOn = date, ShowPreviousYear = request.ShowPreviousYear };
        var current = await _unitOfWork.Accounts.StatementLedgers(branch, year.Id, year.Start, date);
        var previousYear = request.ShowPreviousYear
            ? years.Find(y => y.Id != year.Id && y.Start <= report.PreviousDate && report.PreviousDate <= y.End)
            : null;
        report.HasPreviousYear = previousYear != null;
        var previous = previousYear == null ? [] : await _unitOfWork.Accounts.StatementLedgers(
            branch, previousYear.Id, previousYear.Start, report.PreviousDate);
        report.HasBalances = current.Count > 0 || previous.Count > 0;
        var currentAmounts = current.ToDictionary(l => l.LedgerId, l => Math.Round(l.Closing, 2));
        var previousAmounts = previous.ToDictionary(l => l.LedgerId, l => Math.Round(l.Closing, 2));
        var ledgers = current.Concat(previous).DistinctBy(l => l.LedgerId).ToList();

        decimal Net(List<StatementLedgerBalance> list) =>
            list.Where(l => l.FinalId == 3).Sum(l => Math.Round(l.Closing, 2))
            - list.Where(l => l.FinalId == 4).Sum(l => Math.Round(l.Closing, 2));
        var net = Net(current);
        var priorNet = Net(previous);

        BalanceSheetLine BuildSide(int finalId, List<BalanceSheetLine> lines)
        {
            var asset = finalId == 1;
            var groups = ledgers.Where(l => l.FinalId == finalId)
                .OrderBy(l => l.GroupOrder).ThenBy(l => l.GroupId)
                .ThenBy(l => l.LedgerOrder).ThenBy(l => l.LedgerName).ThenBy(l => l.LedgerId)
                .GroupBy(l => l.GroupId);
            decimal total = 0, priorTotal = 0;
            foreach (var group in groups)
            {
                var amount = group.Sum(l => currentAmounts.GetValueOrDefault(l.LedgerId));
                var prior = group.Sum(l => previousAmounts.GetValueOrDefault(l.LedgerId));
                total += amount;
                priorTotal += prior;
                lines.Add(new(group.Key.ToString(CultureInfo.InvariantCulture), group.First().GroupName,
                    amount, report.HasPreviousYear ? prior : null, true));
                if (request.GroupsOnly) continue;
                foreach (var ledger in group)
                    lines.Add(new(string.IsNullOrWhiteSpace(ledger.LedgerCode) ? ledger.LedgerId.ToString("0", CultureInfo.InvariantCulture) : ledger.LedgerCode,
                        ledger.LedgerName, currentAmounts.GetValueOrDefault(ledger.LedgerId),
                        report.HasPreviousYear ? previousAmounts.GetValueOrDefault(ledger.LedgerId) : null, false));
            }
            var adjustment = Math.Max(0, asset ? -net : net);
            var priorAdjustment = Math.Max(0, asset ? -priorNet : priorNet);
            lines.Add(new("", asset ? "Net Loss for the Year" : "Net Profit for the Year",
                adjustment, report.HasPreviousYear ? priorAdjustment : null, true));
            return new("", asset ? "TOTAL ASSETS" : "TOTAL LIABILITIES", total + adjustment,
                report.HasPreviousYear ? priorTotal + priorAdjustment : null, true);
        }
        report.TotalLiabilities = BuildSide(2, report.Liabilities);
        report.TotalAssets = BuildSide(1, report.Assets);
        return report;
    }
}
