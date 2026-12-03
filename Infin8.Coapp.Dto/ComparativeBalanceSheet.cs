using System.Globalization;

namespace Infin8.Coapp.Dto;

public record BalanceSheetYear(decimal Id, DateTime Start, DateTime End);
public record BalanceSheetLine(string Code, string Name, decimal Current, decimal? Previous, bool IsHeading);

public class ComparativeBalanceSheet
{
    public string Society { get; set; } = "";
    public string Branch { get; set; } = "";
    public DateTime AsOn { get; set; }
    public bool ShowPreviousYear { get; set; }
    public bool HasPreviousYear { get; set; }
    public bool HasBalances { get; set; }
    public List<BalanceSheetLine> Liabilities { get; set; } = [];
    public List<BalanceSheetLine> Assets { get; set; } = [];
    public BalanceSheetLine TotalLiabilities { get; set; } = default!;
    public BalanceSheetLine TotalAssets { get; set; } = default!;
    public decimal Difference => TotalLiabilities.Current - TotalAssets.Current;
    public decimal? PreviousDifference => TotalLiabilities.Previous - TotalAssets.Previous;
    public DateTime PreviousDate => AsOn.AddYears(-1);
    public string Title => $"BALANCE SHEET AS ON {AsOn.ToString("dd MMMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()} (இருப்புநிலைக் குறிப்பு)";
    public const string LiabilityHeading = "LIABILITIES (பொறுப்புகள்)";
    public const string AssetHeading = "ASSETS (சொத்துகள்)";
    public const string Units = "Tamil Nadu Cooperative Societies Act, 1983 | Amounts in Rupees (₹)";
    public const string MissingYear = "No financial year is available for the comparison date.";
    public const string Empty = "No ledger balances were found for the selected dates.";
    public const string CheckLabel = "Balance check (Liabilities − Assets)";
    public const string ImbalanceNote = "The books do not tally. Review the ledger balances before signing.";
    public bool IsUnbalanced => Difference != 0 || PreviousDifference is < 0 or > 0;

    public static string Status(decimal? difference) => difference switch { null => "N/A", 0 => "BALANCED", _ => "NOT BALANCED" };
    public static string Amount(decimal? amount, bool fixedDecimals = false) => amount?.ToString(
        fixedDecimals || amount != decimal.Truncate(amount.Value) ? "N2" : "N0", CultureInfo.GetCultureInfo("en-IN")) ?? "—";
}
