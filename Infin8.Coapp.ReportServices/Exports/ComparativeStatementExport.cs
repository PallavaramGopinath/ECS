using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.RegisterLayout;

namespace Infin8.Coapp.Reporting;

internal static class ComparativeStatementExport
{
    internal static Cell Amount(decimal? value, Style style) => value.HasValue ? new(value, style) : new("—", Style.RightHeading);

    internal static byte[] Write(string format, string sheetName, string society, string title, string branch, string user,
        string leftHeading, string rightHeading, Cell currentHeading, Cell? previousHeading,
        List<BalanceSheetLine> leftRows, List<BalanceSheetLine> rightRows, BalanceSheetLine leftTotal, BalanceSheetLine rightTotal,
        List<string> notices, List<Row> summaryRows, bool accountingAmounts = false)
    {
        const float top = 22, bottom = 546;
        var compare = previousHeading != null;
        float[] half = compare ? [65, 171, 78, 79] : [65, 225, 103];
        float[] widths = [.. half, .. half];
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var font = new SKFont(face, 8);
        using var bold = new SKFont(boldFace, 8);
        var pages = new List<List<Row>>();
        var page = new List<Row>();
        float y = top;

        void Add(Row row) { page.Add(row); y += row.Height; }
        Row Full(string text, Style style) => new(5 + 12 * ReportFiles.Wrap(text, widths.Sum() - 4, bold).Count,
            new Cell(text, style, widths.Length));
        IEnumerable<Cell> Columns(string heading)
        {
            yield return new("Code", Style.ColumnHeading);
            yield return new(heading, Style.ColumnHeading);
            yield return currentHeading;
            if (compare) yield return previousHeading!;
        }
        void StartPage()
        {
            page = [];
            pages.Add(page);
            y = top;
            Add(Full(society, Style.Title));
            Add(Full(title, Style.Title));
            Add(Full(ComparativeBalanceSheet.Units, Style.CenterSignature));
            Add(Full($"Branch {branch}", Style.CenterSignature));
            Add(new(26, [.. Columns(leftHeading), .. Columns(rightHeading)]));
        }

        IEnumerable<Cell> Side(BalanceSheetLine? line)
        {
            if (line == null) return Enumerable.Repeat(new Cell(null), half.Length);
            var style = line.IsHeading ? Style.Heading : Style.Text;
            var money = accountingAmounts
                ? (line.IsHeading ? Style.BoldAccounting : Style.Accounting)
                : (line.IsHeading ? Style.BoldAmount : Style.Amount);
            List<Cell> cells = [new(line.Code, style), new(line.Name, style), Amount(line.Current, money)];
            if (compare) cells.Add(Amount(line.Previous, money));
            return cells;
        }
        Row Pair(BalanceSheetLine? left, BalanceSheetLine? right)
        {
            Cell[] cells = [.. Side(left), .. Side(right)];
            var lines = cells.Select((c, i) => c.Value is string s
                ? ReportFiles.Wrap(s, widths[i] - 4, c.Style == Style.Heading ? bold : font).Count : 1).Max();
            return new(2 + 12 * lines, cells);
        }
        StartPage();
        foreach (var notice in notices) Add(Full(notice, Style.Signature));
        var count = Math.Max(rightRows.Count, leftRows.Count);
        for (int i = 0; i < count; i++)
        {
            var row = Pair(leftRows.ElementAtOrDefault(i), rightRows.ElementAtOrDefault(i));
            if (y + row.Height > bottom) StartPage();
            Add(row);
        }

        var summary = new List<Row> { Pair(leftTotal, rightTotal) };
        summary.AddRange(summaryRows);
        Row signatures = new(16, new("Secretary / Special Officer", Style.Signature, half.Length),
            new("President / Chairperson", Style.RightSignature, half.Length));
        var audit = Full("Audited by: Department of Cooperative Audit, Tamil Nadu", Style.Signature);
        var signatureHeight = signatures.Height + audit.Height;
        if (y + summary.Sum(r => r.Height) + 12 + signatureHeight > bottom) StartPage();
        foreach (var row in summary) Add(row);
        Add(new(bottom - y - signatureHeight));
        Add(signatures);
        Add(audit);

        var printed = $"Printed {DateTime.Now:dd-MM-yyyy HH:mm} by {user}";
        for (int i = 0; i < pages.Count; i++)
        {
            var gap = bottom - top - pages[i].Sum(r => r.Height);
            if (gap > 0) pages[i].Add(new(gap));
            pages[i].Add(new(16, new(printed, Style.Signature, half.Length),
                new($"Page {i + 1} / {pages.Count}", Style.RightSignature, half.Length)));
        }
        return new RegisterLayout(sheetName, 28, top, widths, Paper.LandscapeA4).Write(format, pages, font, bold);
    }
}
