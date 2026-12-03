using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.RegisterLayout;

namespace Infin8.Coapp.Reporting;

public static class ReceiptAndChargesExport
{
    private const float Top = 70, FooterTop = 515, RowHeight = 18;
    private static readonly float[] Widths = [88, 34, 213, 72, 72, 72, 72, 72, 72];

    public static byte[] Write(string format, string society, DateTime from, DateTime to,
        IReadOnlyList<rptFinReceiptAndCharges> postings)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 10);
        using var bold = new SKFont(boldFace, 10);
        List<List<Row>> pages = [];
        float y = Top;
        void Add(Row row) { pages[^1].Add(row); y += row.Height; }
        void StartPage()
        {
            pages.Add([]);
            y = Top;
            Add(new(23 + 12 * (ReportFiles.Wrap(society, Widths.Sum() - 4, bold).Count - 1),
                new Cell(society, Style.Title, 9)));
            Add(new(pages.Count == 1 ? 31 : 26,
                new Cell($"Receipt And Charges from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}", Style.Title, 9)));
            Add(new(RowHeight, new(null), new("Sl No", Style.Heading), new("Ledger Name", Style.Heading),
                new("RECEIPT", Style.CenterHeading, 3), new("PAYMENT", Style.CenterHeading, 3)));
            Cell beginning = new("Beginning the\nPeriod", Style.CenterHeading);
            Cell during = new("During the\nPeriod", Style.CenterHeading);
            Cell end = new("End of the\nPeriod", Style.CenterHeading);
            Add(new(27, new(null), new(null), new(null), beginning, during, end, beginning, during, end));
        }

        StartPage();
        var serial = 0;
        var ledgers = postings.Where(p => p.Led_Id != 0).ToList();
        foreach (var group in ledgers.GroupBy(p => new { p.Grp_Id, p.Grp_Name })
                     .OrderBy(g => g.Key.Grp_Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Key.Grp_Id))
        {
            var details = group.OrderBy(p => p.Led_Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Led_Id)
                .Select(p =>
                {
                    var height = Math.Max(RowHeight, ReportFiles.Wrap(p.Led_Name ?? "", Widths[2] - 4, regular).Count * 12 + 3);
                    return new Row(height, new(++serial, Style.Serial), new(p.Led_Name),
                        new(p.Beg_Rpt, Style.Amount), new(p.Dur_Rpt, Style.Amount), new(p.Tot_Rpt, Style.Amount),
                        new(p.Beg_Pmt, Style.Amount), new(p.Dur_Pmt, Style.Amount), new(p.Tot_Pmt, Style.Amount)) { FirstColumn = 1 };
                }).ToList();
            // Keep the last ledger with its subtotal. Restart the merged group cell on continuation pages.
            int index = 0;
            while (index < details.Count)
            {
                float Required(int i) => details[i].Height + (i == details.Count - 1 ? RowHeight : 0);
                var groupTextHeight = 3 + ReportFiles.Wrap(group.Key.Grp_Name ?? "", Widths[0] - 4, bold).Count * 12;
                if (y + Math.Max(groupTextHeight, RowHeight + Required(index)) > FooterTop) StartPage();
                var groupTop = y;
                var headingIndex = pages[^1].Count;
                Add(new(RowHeight));
                do { Add(details[index++]); }
                while (index < details.Count && y + Required(index) <= FooterTop);
                if (index == details.Count)
                    Add(new Row(RowHeight, [new(null), new(null), .. AmountCells(Totals(group))]) { FirstColumn = 1 });

                var span = pages[^1].Count - headingIndex;
                var headingHeight = RowHeight + Math.Max(0, groupTextHeight - (y - groupTop));
                pages[^1][headingIndex] = new(headingHeight, new(group.Key.Grp_Name, Style.Month, RowSpan: span),
                    new(null), new(null), new(null), new(null), new(null), new(null), new(null), new(null));
                y += headingHeight - RowHeight;
                if (index < details.Count) StartPage();
            }
        }

        if (ledgers.Count == 0)
            Add(new(RowHeight, new Cell("No posted ledger transactions through the selected end date.", Style.Text, 9)));

        if (y + 3 * RowHeight > FooterTop) StartPage();
        var totals = Totals(ledgers);
        var cash = postings.FirstOrDefault();
        double opening = cash?.Rpt_Beg_OB ?? 0, periodOpening = cash?.Rpt_Dur_OB ?? 0, closing = cash?.Pmt_End_CB ?? 0;
        double[] balances = [opening, periodOpening, opening, periodOpening, closing, closing];
        void Summary(string label, double[] values) =>
            Add(new(RowHeight, [new(null), new(null), new(label, Style.Heading), .. AmountCells(values)]));
        Summary("Total", totals);
        Summary("Opening/Closing Balance", balances);
        Summary("Grand Total", totals.Zip(balances, (total, balance) => total + balance).ToArray());

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var gap = FooterTop - Top - page.Sum(row => row.Height);
            if (gap > 0) page.Add(new(gap));
            page.Add(new(RowHeight, new Cell($"Page No : {i + 1}/{pages.Count}", Style.RightSignature, 9)));
        }
        return new RegisterLayout("Receipt and Charges", 74, Top, Widths, Paper.LandscapeLegal).Write(format, pages, regular, bold);
    }

    private static double[] Totals(IEnumerable<rptFinReceiptAndCharges> rows) =>
        [rows.Sum(p => p.Beg_Rpt), rows.Sum(p => p.Dur_Rpt), rows.Sum(p => p.Tot_Rpt),
         rows.Sum(p => p.Beg_Pmt), rows.Sum(p => p.Dur_Pmt), rows.Sum(p => p.Tot_Pmt)];

    private static IEnumerable<Cell> AmountCells(double[] values) =>
        values.Select(value => new Cell(value, Style.BoldAmount));
}
