using System.Globalization;
using Infin8.Coapp.Utility;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

// Draw the TSIS table (including its grouped columns, subtotals and form particulars)
// on the same A4 stationery as the member statements. Both formats use the same cells.
internal static class StatementTableExport
{
    private sealed record Cell(SheetCell Source, int Column, string[] Text, bool Numeric);
    private sealed record Row(SheetRow Source, List<Cell> Cells, float Height);

    internal static byte[] Write(string format, Heading heading, ReportTable table, string sheetName = "Loan report", bool sectionHeaders = false, bool landscapePaper = false, bool matchPrintedPages = false)
    {
        var count = Math.Max(1, Math.Max(table.Widths.Count, table.Rows.Select(r => r.Cells.Sum(c => c.Span)).DefaultIfEmpty().Max()));
        var landscape = landscapePaper || count > 8 || table.PageWidth > table.PageHeight;
        var weights = Enumerable.Range(0, count).Select(i => Math.Max(.5, table.Widths.ElementAtOrDefault(i))).ToArray();
        var total = weights.Sum();
        var widths = weights.Select(w => (float)(w / total * (landscape ? LandscapeTableWidth : TableWidth))).ToArray();
        var layout = new Layout(sheetName, widths, widths.Select(w => Math.Max(10d, w / 4.2)).ToArray(), [], [], 0, [],
            (Math.Max(0, count - 3), Math.Min(count, 3)), [], Landscape: landscape);
        using var pdf = new Pdf(heading, layout);
        var rows = table.Rows.Select(Measure).ToList();
        var headers = rows.Where(r => r.Source.Header).ToList();
        List<Row> currentHeaders = sectionHeaders ? [] : headers;
        if (rows.Count == headers.Count)
            rows.Add(Measure(new([new("No records for this selection.", count)])));
        float bodyTop = pdf.DrawHeading(null, false);
        List<List<Row>> pages = [[]];
        float y = bodyTop;
        for (int i = 0; (format != "xlsx" || matchPrintedPages) && i < rows.Count; i++)
        {
            var row = rows[i];
            if (pages[^1].Count > 0 && (y + row.Height > pdf.BodyBottom || table.PageBreaks.Contains(i)))
            {
                pages.Add([]);
                y = bodyTop;
                if (!row.Source.Header && !table.PageBreaks.Contains(i))
                    foreach (var header in currentHeaders) { pages[^1].Add(header); y += header.Height; }
            }
            if (sectionHeaders && table.PageBreaks.Contains(i)) currentHeaders.Clear();
            if (sectionHeaders && row.Source.Header) currentHeaders.Add(row);
            pages[^1].Add(row);
            y += row.Height;
        }

        if (format == "xlsx")
        {
            int repeat = sectionHeaders ? 0 : rows.TakeWhile(r => r.Source.Header).Count();
            var sheet = new Sheet(heading, layout, repeat);
            var printedBreaks = new List<int>();
            IEnumerable<Row> sheetRows = rows;
            if (matchPrintedPages)
            {
                int countBefore = 0;
                foreach (var page in pages)
                {
                    if (countBefore > 0) printedBreaks.Add(countBefore);
                    countBefore += page.Count;
                }
                sheetRows = pages.SelectMany(page => page);
            }
            foreach (var row in sheetRows)
            {
                var line = sheet.Row(Math.Max(15, row.Height * 1.2));
                foreach (var cell in row.Cells)
                {
                    var v = cell.Source.Value is string text ? text.Trim() : cell.Source.Value;
                    var style = row.Source.Header ? X.HeadText : v is DateTime ? X.Date :
                        cell.Numeric && v is not (int or long or short) ? (row.Source.Emphasis ? X.TotalAmount : X.Amount) :
                        row.Source.Emphasis ? X.TotalLabel : cell.Numeric ? X.Serial : X.Text;
                    sheet.Put(line, cell.Column, v is DateTime d && d.Year < 1900 ? null : v, style, cell.Source.Span);
                }
            }
            return sheet.Build(matchPrintedPages ? printedBreaks : sectionHeaders ? table.PageBreaks : null);
        }

        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = heading.Title, Author = heading.Society });
        var generated = DateTime.Now.ToString("dd-MM-yyyy HH:mm");
        for (int i = 0; i < pages.Count; i++)
        {
            var canvas = document.BeginPage(pdf.PageWidth, pdf.PageHeight);
            y = pdf.DrawHeading(canvas, false);
            foreach (var row in pages[i])
            {
                var fill = row.Source.Header ? pdf.Ink.HeaderFill : row.Source.Emphasis ? pdf.Ink.BandFill : null;
                if (fill != null) canvas.DrawRect(SKRect.Create(Left, y, pdf.TableWidth, row.Height), fill);
                var font = row.Source.Header || row.Source.Emphasis ? pdf.Fonts.Bold : pdf.Fonts.Body;
                foreach (var cell in row.Cells)
                {
                    var x = pdf.X[cell.Column];
                    var w = pdf.X[cell.Column + cell.Source.Span] - x;
                    canvas.DrawRect(SKRect.Create(x, y, w, row.Height), row.Source.Header ? pdf.Ink.Medium : pdf.Ink.Light);
                    if (cell.Source.Image != null)
                    {
                        using var photo = SKBitmap.Decode(cell.Source.Image);
                        if (photo != null)
                        {
                            float scale = Math.Min((row.Height - 4) / photo.Height, (w - 4) / photo.Width);
                            canvas.DrawBitmap(photo, SKRect.Create(x + 2, y + 2, photo.Width * scale, photo.Height * scale));
                        }
                    }
                    for (var j = 0; j < cell.Text.Length; j++)
                        Text(canvas, cell.Text[j], x, w, y + 10 + j * Leading,
                            cell.Numeric ? SKTextAlign.Right : SKTextAlign.Left, font, pdf.Ink.Text, 2);
                }
                canvas.DrawRect(SKRect.Create(Left, y, pdf.TableWidth, row.Height), pdf.Ink.Light);
                y += row.Height;
            }
            canvas.DrawLine(Left, pdf.FooterRule, pdf.Right, pdf.FooterRule, pdf.Ink.Medium);
            canvas.DrawText($"Generated on {generated} · Branch {heading.Branch}", Left, pdf.FooterRule + 11, SKTextAlign.Left, pdf.Fonts.Footer, pdf.Ink.Muted);
            Text(canvas, heading.Title, Left + pdf.TableWidth * .3f, pdf.TableWidth * .4f, pdf.FooterRule + 11, SKTextAlign.Center, pdf.Fonts.Footer, pdf.Ink.Muted);
            canvas.DrawText($"Page {i + 1} of {pages.Count}", pdf.Right, pdf.FooterRule + 11, SKTextAlign.Right, pdf.Fonts.Footer, pdf.Ink.Muted);
            document.EndPage();
        }
        document.Close();
        return stream.ToArray();

        Row Measure(SheetRow row)
        {
            int col = 0, lines = 1;
            List<Cell> cells = [];
            foreach (var cell in row.Cells)
            {
                bool numeric = cell.Value is double or decimal or float or int or long or short;
                string value = cell.Value switch {
                    DateTime d => d.Year >= 1900 ? d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : "",
                    double or decimal or float => Convert.ToDouble(cell.Value).ToString("N2", Indian),
                    _ => cell.Value?.ToString()?.Trim() ?? ""
                };
                var available = Math.Max(1, pdf.X[col + cell.Span] - pdf.X[col] - 4);
                string[] text = numeric || cell.Value is DateTime ? [value] : ReportFiles.Wrap(value, available,
                    row.Header || row.Emphasis ? pdf.Fonts.Bold : pdf.Fonts.Body).ToArray();
                cells.Add(new(cell, col, text, numeric));
                lines = Math.Max(lines, text.Length);
                col += cell.Span;
            }
            var height = (row.Header ? 16 : 13) + (lines - 1) * Leading;
            return new(row, cells, cells.Any(c => c.Source.Image != null) ? Math.Max(60, height) : height);
        }
    }
}
