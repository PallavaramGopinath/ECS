using System.Globalization;

namespace Infin8.Coapp.Dto;

public class ProfitLossStatement
{
    public string Society { get; set; } = "";
    public string Branch { get; set; } = "";
    public BalanceSheetYear Year { get; set; } = default!;
    public BalanceSheetYear? PreviousYear { get; set; }
    public List<BalanceSheetLine> Expenditure { get; set; } = [];
    public List<BalanceSheetLine> Income { get; set; } = [];
    public BalanceSheetLine TotalExpenditure { get; set; } = default!;
    public BalanceSheetLine TotalIncome { get; set; } = default!;
    public List<BalanceSheetLine> Summary { get; set; } = [];

    public const string ExpenditureHeading = "EXPENDITURE (செலவுகள்)";
    public const string IncomeHeading = "INCOME (வரவுகள்)";
    public const string MissingYear = "No preceding financial year is available for this branch.";
    public const string Empty = "No income or expenditure ledgers match this selection.";
    public bool HasLedgers { get; set; }
    public string Title => $"PROFIT AND LOSS ACCOUNT (INCOME & EXPENDITURE) FOR THE YEAR ENDED {Year.End.ToString("dd MMMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()} (இலாப நட்டக் கணக்கு)";
    public string CurrentHeading => $"Year {Year.Start:yyyy}–{Year.End:yy} (₹)";
    public string PreviousHeading => PreviousYear is {} prior ? $"Year {prior.Start:yyyy}–{prior.End:yy} (₹)" : "Previous year (₹)";
    public string CurrentStatus => ComparativeBalanceSheet.Status(TotalExpenditure.Current - TotalIncome.Current);
    public string PreviousStatus => ComparativeBalanceSheet.Status(TotalExpenditure.Previous - TotalIncome.Previous);
    public static string Amount(decimal? amount) => amount switch
    {
        null or 0 => "–",
        < 0 => $"({ComparativeBalanceSheet.Amount(-amount)})",
        _ => ComparativeBalanceSheet.Amount(amount)
    };
}
