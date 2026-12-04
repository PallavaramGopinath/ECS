using Infin8.Coapp.Dto;
using static Infin8.Coapp.Reporting.RegisterLayout;
using static Infin8.Coapp.Reporting.ComparativeStatementExport;

namespace Infin8.Coapp.Reporting;

public static class ProfitLossExport
{
    public static byte[] Write(string format, ProfitLossStatement report, string user)
    {
        var summary = report.Summary.Select(line => new Row(16, new(line.Name, Style.Heading, 2),
            Amount(line.Current, Style.Accounting), Amount(line.Previous, Style.Accounting))).ToList();
        summary.Add(new(16, new("Status", Style.Heading, 2), new(report.CurrentStatus, Style.RightHeading),
            new(report.PreviousStatus, Style.RightHeading)));
        var notices = new List<string>();
        if (!report.HasLedgers) notices.Add(ProfitLossStatement.Empty);
        if (report.PreviousYear == null) notices.Add(ProfitLossStatement.MissingYear);
        return ComparativeStatementExport.Write(format, "Profit and Loss", report.Society, report.Title, report.Branch, user,
            ProfitLossStatement.ExpenditureHeading, ProfitLossStatement.IncomeHeading,
            new(report.CurrentHeading, Style.ColumnHeading), new(report.PreviousHeading, Style.ColumnHeading),
            report.Expenditure, report.Income, report.TotalExpenditure, report.TotalIncome, notices, summary, accountingAmounts: true);
    }
}
