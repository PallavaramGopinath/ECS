using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using SkiaSharp;

namespace Infin8.Coapp.Reporting;

public static class ChittaBookExport
{
    // The printed Chitta register has a binding margin on the left.
    private const float Left = 99, Top = 72, Bottom = 788, PageWidth = 595.44f, PageHeight = 841.68f;
    private static readonly float[] Widths = [65, 231, 78, 81];
    private enum Style { Text, Heading, Amount, BoldAmount, Title, Date, RightHeading, Signature, CenterSignature }
    private sealed record Cell(object? Value, Style Style = Style.Text, int Span = 1);
    private sealed record Row(float Height, params Cell[] Cells);

    public static byte[] Write(string format, string society, DateTime from, DateTime to,
        IEnumerable<rptDayBook2> postings, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 10);
        using var bold = new SKFont(boldFace, 10);
        List<List<Row>> pages = [];
        float y = Top;
        void Add(Row row) { pages[^1].Add(row); y += row.Height; }
        void Start(DateTime? date)
        {
            pages.Add([]);
            y = Top;
            if (pages.Count == 1)
                Add(new(Math.Max(28, 12 * ReportFiles.Wrap(society, Widths.Sum() - 4, bold).Count + 8),
                    new Cell(society, Style.Title, 4)));
            Add(new(18, new("Trn No", Style.Heading), new("Particulars", Style.Heading),
                new("Receipts", Style.RightHeading), new("Payments", Style.RightHeading)));
            if (date.HasValue) Add(new(18, new Cell(date.Value, Style.Date, 4)));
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
                if (y + 6 + 12 * lineCount > Bottom && pages[^1].Last().Cells[0].Style != Style.Date)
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
            Add(new(18, new Cell($"No posted cash transactions from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}.", Style.Text, 4)));
        }
        return format switch {
            "pdf" => Pdf(pages, regular, bold),
            "xlsx" => Workbook(pages),
            _ => throw new ArgumentException("Unsupported Chitta Book format.", nameof(format))
        };
    }

    private static bool IsBold(Style style) => style is Style.Heading or Style.RightHeading or Style.BoldAmount or Style.Title or Style.Date;
    private static bool HasBorder(Style style) => style is not (Style.Title or Style.Signature or Style.CenterSignature);
    private static SKTextAlign Alignment(Style style) => style switch {
        Style.Amount or Style.BoldAmount or Style.RightHeading => SKTextAlign.Right,
        Style.Date or Style.Title or Style.CenterSignature => SKTextAlign.Center,
        _ => SKTextAlign.Left
    };

    private static byte[] Pdf(List<List<Row>> pages, SKFont regular, SKFont bold)
    {
        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream);
        using var rule = new SKPaint { Color = SKColors.LightGray, StrokeWidth = .65f, Style = SKPaintStyle.Stroke };
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        foreach (var page in pages)
        {
            var canvas = document.BeginPage(PageWidth, PageHeight);
            float y = Top;
            foreach (var row in page)
            {
                int column = 0;
                float x = Left;
                foreach (var cell in row.Cells)
                {
                    var width = Widths[column..(column + cell.Span)].Sum();
                    if (HasBorder(cell.Style)) canvas.DrawRect(SKRect.Create(x, y, width, row.Height), rule);
                    var font = IsBold(cell.Style) ? bold : regular;
                    var align = Alignment(cell.Style);
                    var anchor = align == SKTextAlign.Right ? x + width - 2 : align == SKTextAlign.Center ? x + width / 2 : x + 2;
                    var value = cell.Value switch {
                        DateTime date => date.ToString("'CHITTA BOOK DATE 'dd-MM-yyyy", CultureInfo.InvariantCulture),
                        double amount => amount.ToString("0.00", CultureInfo.InvariantCulture),
                        _ => cell.Value?.ToString() ?? ""
                    };
                    var lines = cell.Value is double ? [value] : ReportFiles.Wrap(value, width - 4, font);
                    float baseline = y + (cell.Style == Style.Title ? 14 : 12);
                    foreach (var line in lines)
                    {
                        font.ScaleX = Math.Min(1, (width - 4) / Math.Max(1, font.MeasureText(line)));
                        canvas.DrawText(line, anchor, baseline, align, font, ink);
                        font.ScaleX = 1;
                        baseline += 12;
                    }
                    x += width;
                    column += cell.Span;
                }
                y += row.Height;
            }
            document.EndPage();
        }
        document.Close();
        return stream.ToArray();
    }

    private static byte[] Workbook(List<List<Row>> pages)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var data = new XElement(ns + "sheetData");
        var merges = new XElement(ns + "mergeCells");
        var breaks = new XElement(ns + "rowBreaks");
        int rowNumber = 0;
        foreach (var page in pages)
        {
            if (rowNumber > 0) breaks.Add(new XElement(ns + "brk", new XAttribute("id", rowNumber),
                new XAttribute("max", 16383), new XAttribute("man", 1)));
            foreach (var row in page)
            {
                var element = new XElement(ns + "row", new XAttribute("r", ++rowNumber),
                    new XAttribute("ht", row.Height), new XAttribute("customHeight", 1));
                int column = 0;
                foreach (var cell in row.Cells)
                {
                    string Address(int c) => $"{(char)('A' + c)}{rowNumber}";
                    var address = Address(column);
                    if (cell.Span > 1) merges.Add(new XElement(ns + "mergeCell",
                        new XAttribute("ref", address + ":" + Address(column + cell.Span - 1))));
                    var c = new XElement(ns + "c", new XAttribute("r", address), new XAttribute("s", (int)cell.Style + 1));
                    if (cell.Value is double number) c.Add(new XElement(ns + "v", number));
                    else if (cell.Value is DateTime date) c.Add(new XElement(ns + "v", date.ToOADate()));
                    else if (cell.Value != null) c.Add(new XAttribute("t", "inlineStr"),
                        new XElement(ns + "is", new XElement(ns + "t", cell.Value)));
                    element.Add(c);
                    column += cell.Span;
                }
                data.Add(element);
            }
        }
        var sheet = new XElement(ns + "worksheet",
            new XElement(ns + "sheetPr", new XElement(ns + "pageSetUpPr", new XAttribute("fitToPage", 1))),
            new XElement(ns + "sheetViews", new XElement(ns + "sheetView", new XAttribute("workbookViewId", 0), new XAttribute("showGridLines", 0))),
            new XElement(ns + "cols", Widths.Select((w,i) => new XElement(ns + "col", new XAttribute("min", i + 1),
                new XAttribute("max", i + 1), new XAttribute("width", w / 5.55), new XAttribute("customWidth", 1)))),
            data, merges,
            new XElement(ns + "pageMargins", new XAttribute("left", Left / 72), new XAttribute("right", .5),
                new XAttribute("top", 1), new XAttribute("bottom", .65), new XAttribute("header", 0), new XAttribute("footer", 0)),
            new XElement(ns + "pageSetup", new XAttribute("paperSize", 9), new XAttribute("orientation", "portrait"), new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)));
        if (breaks.HasElements)
        {
            breaks.SetAttributeValue("count", pages.Count - 1);
            breaks.SetAttributeValue("manualBreakCount", pages.Count - 1);
            sheet.Add(breaks);
        }
        return SingleSheetWorkbook.CreateStyled("Chitta Book", sheet.ToString(), WorkbookStyles(ns));
    }

    private static string WorkbookStyles(XNamespace ns)
    {
        XElement Font(bool bold) => new(ns + "font", bold ? new XElement(ns + "b") : null,
            new XElement(ns + "sz", new XAttribute("val", 10)), new XElement(ns + "name", new XAttribute("val", "Arial")));
        XElement Format(Style style) => new(ns + "xf",
            new XAttribute("numFmtId", style == Style.Date ? 164 : style is Style.Amount or Style.BoldAmount ? 2 : 0),
            new XAttribute("fontId", IsBold(style) ? 1 : 0), new XAttribute("fillId", 0),
            new XAttribute("borderId", HasBorder(style) ? 1 : 0), new XAttribute("xfId", 0),
            new XAttribute("applyNumberFormat", 1), new XAttribute("applyFont", 1), new XAttribute("applyBorder", 1),
            new XAttribute("applyAlignment", 1), new XElement(ns + "alignment",
                new XAttribute("horizontal", Alignment(style).ToString().ToLowerInvariant()), new XAttribute("vertical", "center"),
                new XAttribute("wrapText", style is Style.Amount or Style.BoldAmount ? 0 : 1)));
        var standard = new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0),
            new XAttribute("fillId", 0), new XAttribute("borderId", 0));
        var styles = Enum.GetValues<Style>();
        return new XElement(ns + "styleSheet",
            new XElement(ns + "numFmts", new XAttribute("count", 1), new XElement(ns + "numFmt",
                new XAttribute("numFmtId", 164), new XAttribute("formatCode", "\"CHITTA BOOK DATE \"dd-mm-yyyy"))),
            new XElement(ns + "fonts", new XAttribute("count", 2), Font(false), Font(true)),
            new XElement(ns + "fills", new XAttribute("count", 2), new[] { "none","gray125" }.Select(p =>
                new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", p))))),
            new XElement(ns + "borders", new XAttribute("count", 2), new XElement(ns + "border"),
                new XElement(ns + "border", new[] { "left","right","top","bottom" }.Select(side =>
                    new XElement(ns + side, new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD3D3D3")))))),
            new XElement(ns + "cellStyleXfs", new XAttribute("count", 1), standard),
            new XElement(ns + "cellXfs", new XAttribute("count", styles.Length + 1), standard, styles.Select(Format)),
            new XElement(ns + "cellStyles", new XAttribute("count", 1), new XElement(ns + "cellStyle",
                new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)))).ToString();
    }
}
