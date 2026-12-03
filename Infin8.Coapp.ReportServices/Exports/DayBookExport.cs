using System.Globalization;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using SkiaSharp;

namespace Infin8.Coapp.Reporting;

public static class DayBookExport
{
    // A4 landscape, with a 24-point margin at each side.
    private static readonly float[] Widths = [52, 108, 138, 28, 60, 60, 60, 108, 60, 60, 60];
    private const string AmountFormat = "#,##0.00";
    private enum Kind { Date, Ledger, Detail, Subtotal, Summary, Footer, Empty }
    private sealed record Row(Kind Kind, params SheetCell[] Cells);
    private sealed record LineCell(float Width, List<string> Lines, bool Right);
    private sealed record PrintRow(Kind Kind, List<LineCell> Cells, int Lines);

    public static byte[] Write(string format, string society, string branch, DateTime from, DateTime to,
        IEnumerable<rptDayBook2> postings) =>
        WriteBook(format, society, branch, from, to, postings, "Day Book", null);

    public static byte[] WriteChittaBook(string format, string society, string branch, DateTime from, DateTime to,
        IEnumerable<rptDayBook2> postings, string? firstSignature, string? secondSignature, string? thirdSignature) =>
        WriteBook(format, society, branch, from, to, postings, "Chitta Book",
            new Row(Kind.Footer, new(firstSignature, 4), new(secondSignature, 3), new(thirdSignature, 4)));

    private static byte[] WriteBook(string format, string society, string branch, DateTime from, DateTime to,
        IEnumerable<rptDayBook2> postings, string title, Row? chittaSignatures)
    {
        string[] headings = [society, $"Branch {branch} — General Accounts", title,
            $"Period: {from:dd-MM-yyyy} to {to:dd-MM-yyyy}"];
        var rows = BuildRows(postings, chittaSignatures);
        if (format == "pdf") return Pdf(headings, rows);
        if (format != "xlsx") throw new ArgumentException("Unsupported book export format.", nameof(format));

        List<SheetRow> sheet = [
            new([new("Voc Date"), new("Rpt No"), new("Particulars"), new("GLF"), new("Receipts", 3),
                new("Voc No"), new("Payments", 3)], Header: true),
            new([new(null, 4), new("Cash"), new("Adjustment"), new("Total"), new(null),
                new("Cash"), new("Adjustment"), new("Total")], Header: true)
        ];
        sheet.AddRange(rows.Select(r => new SheetRow(r.Cells.ToList(), Emphasis: r.Kind != Kind.Detail)));
        return ReportWorkbook.Write(headings, Widths.Select(w => w / 72d).ToArray(), sheet, landscape: true);
    }

    private static List<Row> BuildRows(IEnumerable<rptDayBook2> postings, Row? chittaSignatures)
    {
        List<Row> rows = [];
        static SheetCell Amount(double? value) => new(value, NumberFormat: AmountFormat);
        static SheetCell DetailAmount(double value) => Amount(value == 0 ? null : value);
        static Row Summary(string label, double receipts, double? receiptAdjustment, double receiptTotal,
            double payments, double? paymentAdjustment, double paymentTotal) =>
            new(Kind.Summary, new(label, 4), Amount(receipts), Amount(receiptAdjustment), Amount(receiptTotal),
                new(null), Amount(payments), Amount(paymentAdjustment), Amount(paymentTotal));

        foreach (var day in postings.GroupBy(p => p.Voc_Date.Date).OrderBy(g => g.Key))
        {
            rows.Add(new(Kind.Date, new SheetCell(day.Key, 11, "dd-MM-yyyy")));
            foreach (var ledger in day.GroupBy(p => p.Led_Id).OrderBy(g => g.First().Led_Name, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(g => g.Key))
            {
                rows.Add(new(Kind.Ledger, new SheetCell(ledger.First().Led_Name, 11)));
                foreach (var p in ledger)
                {
                    rows.Add(new(Kind.Detail, new(p.Voc_Date.Date, NumberFormat: "dd-MM-yyyy"),
                        new(p.voc_rpt != 0 ? p.voc_rpt_No : null), new(p.voc_narr), new(null),
                        DetailAmount(p.voc_cash_rpt), DetailAmount(p.voc_adj_rpt), new(null),
                        new(p.voc_pmt != 0 ? p.voc_pmt_No : null), DetailAmount(p.voc_cash_pmt),
                        DetailAmount(p.voc_adj_pmt), new(null)));
                }
                rows.Add(new(Kind.Subtotal, new("SUB TOTAL", 4), new(null), new(null), Amount(ledger.Sum(p => p.voc_rpt)),
                    new(null), new(null), new(null), Amount(ledger.Sum(p => p.voc_pmt))));
            }
            var cashIn = day.Sum(p => p.voc_cash_rpt);
            var cashOut = day.Sum(p => p.voc_cash_pmt);
            var adjIn = day.Sum(p => p.voc_adj_rpt);
            var adjOut = day.Sum(p => p.voc_adj_pmt);
            var opening = day.First().Fin_db_ob;
            // Chitta closes on the cash entries printed for the day, as in its RDLC.
            var closing = chittaSignatures == null ? day.First().Fin_db_cb : opening + cashIn - cashOut;
            rows.Add(Summary("Total", cashIn, adjIn, cashIn + adjIn, cashOut, adjOut, cashOut + adjOut));
            rows.Add(Summary("Opening / Closing Balance", opening, null, opening, closing, null, closing));
            rows.Add(Summary("Grand Total", cashIn + opening, adjIn, cashIn + adjIn + opening,
                cashOut + closing, adjOut, cashOut + adjOut + closing));
            if (chittaSignatures != null)
            {
                rows.Add(new(Kind.Footer, new SheetCell(day.First().RsInWords, 11)));
                rows.Add(chittaSignatures);
            }
        }
        if (rows.Count == 0)
        {
            var message = chittaSignatures == null ? "No posted transactions for this period." : "No posted cash transactions for this period.";
            rows.Add(new(Kind.Empty, new SheetCell(message, 11)));
        }
        return rows;
    }

    private static byte[] Pdf(string[] headings, List<Row> rows)
    {
        const float width = 842, height = 595, left = 24, bottom = 558, leading = 9;
        using var regular = new SKFont(SKTypeface.Default, 8);
        using var boldFace = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
        using var bold = new SKFont(boldFace, 8);
        using var title = new SKFont(boldFace, 12);
        using var footer = new SKFont(SKTypeface.Default, 7);
        using var muted = new SKPaint { IsAntialias = true, Color = new SKColor(96, 96, 96) };
        using var ink = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        using var gray = new SKPaint { Color = new SKColor(245, 245, 245) };
        using var border = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = .7f };

        // Measure both headings and detail before assigning pages, so the footer can show the full page count.
        var titleLines = ReportFiles.Wrap(headings[0], width - 2 * left, title);
        float headerY = 73 + (titleLines.Count - 1) * 14;
        float firstY = headerY + 32;
        PrintRow Measure(Row row)
        {
            List<LineCell> cells = [];
            var col = 0;
            foreach (var cell in row.Cells)
            {
                var w = Widths[col..(col + cell.Span)].Sum();
                var text = cell.Value is IFormattable value
                    ? value.ToString(cell.NumberFormat, CultureInfo.InvariantCulture) : cell.Value?.ToString() ?? "";
                var right = cell.Value is double || (col == 0 && row.Kind is Kind.Summary or Kind.Subtotal);
                List<string> lines = cell.Value is double ? [text] : ReportFiles.Wrap(text, w - 8, row.Kind == Kind.Detail ? regular : bold);
                cells.Add(new(w, lines, right));
                col += cell.Span;
            }
            return new(row.Kind, cells, cells.Max(c => c.Lines.Count));
        }

        var measured = rows.Select(Measure).ToList();
        static float Padding(Kind kind) => kind == Kind.Ledger ? 13 : 7;
        List<List<(PrintRow Row, int Offset, int Count)>> pages = [[]];
        float y = firstY;
        void NewPage() { pages.Add([]); y = firstY; }
        for (int index = 0; index < measured.Count; index++)
        {
            var row = measured[index];
            if (row.Kind == Kind.Date && pages[^1].Count > 0) NewPage();
            var padding = Padding(row.Kind);
            var rowHeight = padding + leading * row.Lines;
            // Keep a ledger heading with at least the first line of its first posting, and keep
            // normal detail rows intact. Exceptionally long narrations can continue on the next sheet.
            var needed = rowHeight;
            if (row.Kind == Kind.Ledger)
                needed += Padding(Kind.Detail) + measured[index + 1].Lines * leading;
            if (row.Kind == Kind.Summary && index + 2 < measured.Count && measured[index + 2].Kind == Kind.Summary)
                needed += 2 * rowHeight;
            if (pages[^1].Count > 0 && y + needed > bottom && pages[^1][^1].Row.Kind != Kind.Ledger) NewPage();
            for (var offset = 0; offset < row.Lines;)
            {
                var count = Math.Min(row.Lines - offset, Math.Max(1, (int)((bottom - y - padding) / leading)));
                pages[^1].Add((row, offset, count));
                y += padding + count * leading;
                offset += count;
                if (offset < row.Lines) NewPage();
            }
        }

        using var stream = new MemoryStream();
        using var pdf = SKDocument.CreatePdf(stream);
        var generated = DateTimeOffset.Now.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
        for (int page = 0; page < pages.Count; page++)
        {
            var canvas = pdf.BeginPage(width, height);
            void Cell(float x, float top, float w, float h, string label, SKTextAlign align)
            {
                var rect = SKRect.Create(x, top, w, h);
                canvas.DrawRect(rect, gray);
                canvas.DrawRect(rect, border);
                var anchor = align == SKTextAlign.Left ? x + 4 : align == SKTextAlign.Right ? x + w - 4 : x + w / 2;
                canvas.DrawText(label, anchor, top + 10, align, bold, ink);
            }
            title.Size = 12;
            y = 33;
            foreach (var line in titleLines)
            {
                canvas.DrawText(line, width / 2, y, SKTextAlign.Center, title, ink);
                y += 14;
            }
            title.Size = 10;
            canvas.DrawText(headings[1], width / 2, y - 2, SKTextAlign.Center, title, ink);
            title.Size = 11;
            canvas.DrawText(headings[2], width / 2, y + 9, SKTextAlign.Center, title, ink);
            canvas.DrawText(headings[3], width / 2, y + 19, SKTextAlign.Center, regular, muted);

            var x = left;
            foreach (var (label, col) in new[] { ("Voc Date", 0), ("Rpt No", 1), ("Particulars", 2), ("GLF", 3) })
            {
                Cell(x, headerY, Widths[col], 32, label, SKTextAlign.Left);
                x += Widths[col];
            }
            void MoneyHeader(string label, int start)
            {
                Cell(x, headerY, Widths[start..(start + 3)].Sum(), 16, label, SKTextAlign.Center);
                foreach (var sub in new[] { "Cash", "Adjustment", "Total" })
                {
                    Cell(x, headerY + 16, Widths[start], 16, sub, SKTextAlign.Right);
                    x += Widths[start++];
                }
            }
            MoneyHeader("Receipts", 4);
            Cell(x, headerY, Widths[7], 32, "Voc No", SKTextAlign.Left);
            x += Widths[7];
            MoneyHeader("Payments", 8);
            y = firstY;
            foreach (var (row, offset, count) in pages[page])
            {
                var padding = Padding(row.Kind);
                float h = padding + count * leading;
                x = left;
                foreach (var cell in row.Cells)
                {
                    var rect = SKRect.Create(x, y, cell.Width, h);
                    if (row.Kind != Kind.Detail) canvas.DrawRect(rect, gray);
                    canvas.DrawRect(rect, border);
                    var font = row.Kind == Kind.Detail ? regular : bold;
                    for (var i = 0; i < count && offset + i < cell.Lines.Count; i++)
                    {
                        var line = cell.Lines[offset + i];
                        if (cell.Right) font.ScaleX = Math.Min(1, (cell.Width - 8) / Math.Max(1, font.MeasureText(line)));
                        canvas.DrawText(line, cell.Right ? x + cell.Width - 4 : x + 4, y + padding / 2 + 7 + i * leading,
                            cell.Right ? SKTextAlign.Right : SKTextAlign.Left, font, ink);
                        font.ScaleX = 1;
                    }
                    x += cell.Width;
                }
                y += h;
            }
            canvas.DrawText($"Generated {generated}", left, height - 26, SKTextAlign.Left, footer, muted);
            canvas.DrawText($"Page {page + 1} / {pages.Count}", width - left, height - 26, SKTextAlign.Right, footer, muted);
            pdf.EndPage();
        }
        pdf.Close();
        return stream.ToArray();
    }
}
