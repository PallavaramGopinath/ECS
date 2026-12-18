using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.RegisterLayout;

namespace Infin8.Coapp.Reporting;

public static class ChittaBookExport
{
    private const float Left = 99, Top = 72, Bottom = 788;
    private static readonly float[] Widths = [65, 231, 78, 81];

    public static byte[] Write(string format, string society, DateTime from, DateTime to,
        IEnumerable<rptDayBook2> postings, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 10);
        using var bold = new SKFont(boldFace, 10);
        var pdf = format == "pdf";
        List<List<Row>> pages = [];
        float y = Top;
        float detailTop = Top;
        void Add(Row row) { pages[^1].Add(row); y += row.Height; }
        void Start(DateTime? date)
        {
            pages.Add([]);
            y = Top;
            if (pages.Count == 1)
                Add(new(Math.Max(pdf ? 20 : 28, 12 * ReportFiles.Wrap(society, Widths.Sum() - 4, bold).Count + 8),
                    new Cell(society, Style.Title, 4)));
            if (pdf)
            {
                object heading = date.HasValue || from.Date == to.Date
                    ? date ?? from.Date
                    : $"CHITTA BOOK {from:dd-MM-yyyy} to {to:dd-MM-yyyy}";
                Add(new(24, new Cell(heading, Style.Title, 4)));
            }
            Add(new(18, new("Trn No", Style.Heading), new("Particulars", Style.Heading),
                new("Receipts", Style.RightHeading), new("Payments", Style.RightHeading)));
            if (!pdf && date.HasValue) Add(new(18, new Cell(date.Value, Style.Date, 4)));
            detailTop = y;
        }

        foreach (var day in postings.GroupBy(p => p.Voc_Date.Date).OrderBy(g => g.Key))
        {
            Start(day.Key);
            foreach (var posting in day)
            {
                var number = posting.voc_rpt != 0 ? posting.voc_rpt_No : posting.voc_pmt_No;
                var numbers = ReportFiles.Wrap(number ?? "", Widths[0] - 4, regular);
                var narration = ReportFiles.Wrap(posting.voc_narr ?? "", Widths[1] - 4, regular);
                var lineCount = Math.Max(numbers.Count, narration.Count);
                if (y + 6 + 12 * lineCount > Bottom && y > detailTop)
                    Start(day.Key);
                for (var offset = 0; offset < lineCount;)
                {
                    var count = Math.Min(lineCount - offset, (int)((Bottom - y - 6) / 12));
                    if (count < 1) { Start(day.Key); continue; }
                    Add(new(6 + count * 12,
                        new(string.Join("\n", numbers.Skip(offset).Take(count))),
                        new(string.Join("\n", narration.Skip(offset).Take(count))),
                        new(offset == 0 ? posting.voc_rpt : null, Style.Amount),
                        new(offset == 0 ? posting.voc_pmt : null, Style.Amount)));
                    offset += count;
                    if (offset < lineCount) Start(day.Key);
                }
            }

            var receipts = day.Sum(p => p.voc_rpt);
            var payments = day.Sum(p => p.voc_pmt);
            var opening = day.First().Fin_db_ob;
            var closing = opening + receipts - payments;
            var words = day.First().RsInWords ?? "";
            var wordsHeight = 6 + 12 * ReportFiles.Wrap(words, Widths.Sum() - 4, regular).Count;
            var signatureLines = new[] {
                ReportFiles.Wrap(firstSignature ?? "", Widths[0] - 4, regular).Count,
                ReportFiles.Wrap(secondSignature ?? "", Widths[1] - 4, regular).Count,
                ReportFiles.Wrap(thirdSignature ?? "", Widths[2] + Widths[3] - 4, regular).Count };
            var signatureHeight = 6 + 12 * signatureLines.Max();
            if (y + 3 * 18 + wordsHeight + 24 + signatureHeight > Bottom) Start(day.Key);
            void Total(string label, double left, double right) =>
                Add(new(18, new(label, Style.Heading, 2), new(left, Style.BoldAmount), new(right, Style.BoldAmount)));
            Total("Total", receipts, payments);
            Total("Opening / Closing Balance", opening, closing);
            Total("Grand Total", opening + receipts, closing + payments);
            Add(new(wordsHeight, new Cell(words, Style.Text, 4)));
            Add(new(24));
            Add(new(signatureHeight, new(firstSignature, Style.Signature), new(secondSignature, Style.CenterSignature),
                new(thirdSignature, Style.CenterSignature, 2)));
        }
        if (pages.Count == 0)
        {
            Start(null);
            var message = pdf ? "No posted cash transactions."
                : $"No posted cash transactions from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}.";
            Add(new(18, new Cell(message, Style.Text, 4)));
        }
        return new RegisterLayout("Chitta Book", Left, Top, Widths).Write(format, pages, regular, bold);
    }
}
