using System.Globalization;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.PortraitRegister;

namespace Infin8.Coapp.Reporting;

public static class GeneralLedgerExport
{
    private const float Top = 34;
    private const float SignatureTop = 777;
    private static readonly float[] Widths = [75, 83, 104, 92, 83];

    public static byte[] Write(string format, string society, DateTime from, DateTime to,
        IEnumerable<rptFinGeneralLedger> postings, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 10);
        using var bold = new SKFont(boldFace, 10);
        List<List<Row>> pages = [];

        List<Row> Header()
        {
            var societyLines = ReportFiles.Wrap(society, Widths.Sum() - 4, bold).Count;
            return [
                new(12 * societyLines + 8, new Cell(society, Style.Title, 5)),
                new(24, new Cell("General Ledger", Style.Title, 5)),
                new(18, new("GL Month", Style.Heading), new("GL Date", Style.Heading),
                    new("Receipts", Style.Heading), new("Payments", Style.Heading), new("Closing Balance", Style.Heading))
            ];
        }

        foreach (var ledger in postings.GroupBy(p => p.Led_Id).OrderBy(g => g.First().Led_Name, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(g => g.Key))
        {
            var name = ledger.First().Led_Name ?? "";
            var lines = ReportFiles.Wrap(name, Widths[0] - 4, bold).Count;
            // Long ledger names can use the adjoining space in the otherwise empty ledger heading.
            Row nameRow = lines <= 3
                ? new(Math.Max(18, lines * 12 + 3), new(name, Style.CenterHeading), new(null, Style.Text, 4))
                : new(6 + ReportFiles.Wrap(name, Widths.Sum() - 4, bold).Count * 12, new Cell(name, Style.CenterHeading, 5));

            foreach (var month in ledger.OrderBy(p => p.GL_Date).GroupBy(p => new { p.GL_Date.Year, p.GL_Date.Month }))
            {
                var page = Header();
                page.Add(nameRow);
                var first = month.First();
                var monthName = first.GL_Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
                page.Add(new(18, new(monthName, Style.Month, RowSpan: month.Count() + 4), new(null), new(null),
                    new("Opening Balance", Style.Heading), new(first.OpeningBalance, Style.OpeningAmount)));
                foreach (var day in month)
                    page.Add(new Row(18, new(day.GL_Date.Date, Style.LedgerDate), new(day.Receipts, Style.Amount),
                        new(day.Payments, Style.Amount), new(day.ClosingBalance, Style.Amount)) { FirstColumn = 1 });

                void Total(string label, double receipts, double payments) =>
                    page.Add(new Row(18, new(label, Style.Heading), new(receipts, Style.BoldAmount),
                        new(payments, Style.BoldAmount), new(null)) { FirstColumn = 1 });
                var receipts = month.Sum(p => p.Receipts);
                var payments = month.Sum(p => p.Payments);
                Total("During Month", receipts, payments);
                Total("Previous Month", first.PreviousRpt, first.PreviousPmt);
                Total("End of Month", receipts + first.PreviousRpt, payments + first.PreviousPmt);

                // Excel caps a single row at 409 points. Split the gap above the printed signatures.
                var gap = SignatureTop - Top - page.Sum(r => r.Height);
                while (gap > 0)
                {
                    var height = Math.Min(400, gap);
                    page.Add(new(height));
                    gap -= height;
                }
                var signatureLines = Math.Max(ReportFiles.Wrap(firstSignature ?? "", Widths[0] + Widths[1] - 4, regular).Count,
                    Math.Max(ReportFiles.Wrap(secondSignature ?? "", Widths[2] - 4, regular).Count,
                        ReportFiles.Wrap(thirdSignature ?? "", Widths[3] + Widths[4] - 4, regular).Count));
                page.Add(new(6 + signatureLines * 12, new(firstSignature, Style.Signature, 2), new(secondSignature, Style.CenterSignature),
                    new(thirdSignature, Style.RightSignature, 2)));
                pages.Add(page);
            }
        }
        if (pages.Count == 0)
        {
            var empty = Header();
            empty.Add(new(18, new Cell($"No postings for the selected ledgers from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}.", Style.Text, 5)));
            pages.Add(empty);
        }
        return new PortraitRegister("General Ledger", 75, Top, Widths).Write(format, pages, regular, bold);
    }
}
