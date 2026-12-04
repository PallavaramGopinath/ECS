using Infin8.Coapp.Dto;
using static Infin8.Coapp.Reporting.ComparativeStatementExport;
using static Infin8.Coapp.Reporting.RegisterLayout;

namespace Infin8.Coapp.Reporting;

public static class BalanceSheetExport
{
    public static byte[] Write(string format, ComparativeBalanceSheet sheet, string user)
    {
        var summary = new List<Row>();
        var check = new List<Cell> { new(ComparativeBalanceSheet.CheckLabel, Style.Heading, 2), Amount(sheet.Difference, Style.CheckAmount) };
        Cell Status(decimal? difference) => new(ComparativeBalanceSheet.Status(difference),
            difference is > 0 or < 0 ? Style.Alert : Style.RightHeading);
        var status = new List<Cell> { new("Status", Style.Heading, 2), Status(sheet.Difference) };
        if (sheet.ShowPreviousYear)
        {
            check.Add(Amount(sheet.PreviousDifference, Style.CheckAmount));
            status.Add(Status(sheet.PreviousDifference));
        }
        summary.Add(new(16, check.ToArray()));
        summary.Add(new(16, status.ToArray()));
        if (sheet.IsUnbalanced) summary.Add(new(17, new Cell(ComparativeBalanceSheet.ImbalanceNote, Style.Signature, sheet.ShowPreviousYear ? 8 : 6)));
        var notices = new List<string>();
        if (!sheet.HasBalances) notices.Add(ComparativeBalanceSheet.Empty);
        if (sheet.ShowPreviousYear && !sheet.HasPreviousYear) notices.Add(ComparativeBalanceSheet.MissingYear);
        return ComparativeStatementExport.Write(format, "Balance Sheet", sheet.Society, sheet.Title, sheet.Branch, user,
            ComparativeBalanceSheet.LiabilityHeading, ComparativeBalanceSheet.AssetHeading, new(sheet.AsOn, Style.AsOn),
            sheet.ShowPreviousYear ? new(sheet.PreviousDate, Style.AsOn) : null, sheet.Liabilities, sheet.Assets,
            sheet.TotalLiabilities, sheet.TotalAssets, notices, summary);
    }
}
