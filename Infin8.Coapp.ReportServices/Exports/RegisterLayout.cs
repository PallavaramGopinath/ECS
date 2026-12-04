using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Utility;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Reporting;

internal sealed class RegisterLayout(string sheetName, float left, float top, float[] widths, RegisterLayout.Paper paper = RegisterLayout.Paper.PortraitA4)
{
    internal enum Paper { PortraitA4, LandscapeLegal, LandscapeA4 }
    internal enum Style { Text, Heading, Amount, BoldAmount, Title, Date, RightHeading, Signature, CenterSignature,
        LedgerDate, OpeningAmount, CenterHeading, Month, RightSignature, Serial, DateHeading, Section, CheckAmount, AsOn, ColumnHeading, Alert, Accounting, BoldAccounting }
    internal sealed record Cell(object? Value, Style Style = Style.Text, int Span = 1, int RowSpan = 1);
    internal sealed record Row(float Height, params Cell[] Cells)
    {
        internal int FirstColumn { get; init; }
    }

    internal byte[] Write(string format, List<List<Row>> pages, SKFont regular, SKFont bold) => format switch {
        "pdf" => Pdf(pages, regular, bold),
        "xlsx" => Workbook(pages, regular.Size),
        _ => throw new ArgumentException("Unsupported register format.", nameof(format))
    };

    private static bool IsBold(Style style) => style is Style.BoldAccounting or Style.Heading or Style.Month or Style.RightHeading or Style.CenterHeading or Style.OpeningAmount or Style.BoldAmount or Style.Title or Style.Date or Style.DateHeading or Style.Section or Style.AsOn or Style.ColumnHeading or Style.Alert;
    private static bool HasBorder(Style style) => style is not (Style.Title or Style.Signature or Style.CenterSignature or Style.RightSignature);
    private static SKTextAlign Alignment(Style style) => style switch {
        Style.Accounting or Style.BoldAccounting or Style.Amount or Style.BoldAmount or Style.OpeningAmount or Style.RightHeading or Style.RightSignature or Style.Serial or Style.DateHeading or Style.CheckAmount or Style.AsOn or Style.Alert => SKTextAlign.Right,
        Style.Date or Style.Title or Style.CenterSignature or Style.CenterHeading or Style.Section => SKTextAlign.Center,
        _ => SKTextAlign.Left
    };

    private byte[] Pdf(List<List<Row>> pages, SKFont regular, SKFont bold)
    {
        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream);
        using var rule = new SKPaint { Color = SKColors.LightGray, StrokeWidth = .65f, Style = SKPaintStyle.Stroke };
        using var headingFill = new SKPaint { Color = new SKColor(239, 242, 243) };
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var tamilFace = paper == Paper.LandscapeA4 ? TamilTypeface() : null;
        using var tamilFont = tamilFace == null ? null : new SKFont(tamilFace, regular.Size);
        using var shaper = tamilFace == null ? null : new SKShaper(tamilFace);
        foreach (var page in pages)
        {
            var canvas = paper switch {
                Paper.LandscapeLegal => document.BeginPage(1008, 612),
                Paper.LandscapeA4 => document.BeginPage(842, 595),
                _ => document.BeginPage(595.44f, 841.68f)
            };
            float y = top;
            for (var i = 0; i < page.Count; i++)
            {
                var row = page[i];
                int column = row.FirstColumn;
                float x = left + widths[..column].Sum();
                foreach (var cell in row.Cells)
                {
                    var width = widths[column..(column + cell.Span)].Sum();
                    if (HasBorder(cell.Style))
                    {
                        var height = cell.RowSpan == 1 ? row.Height : page.Skip(i).Take(cell.RowSpan).Sum(r => r.Height);
                        var rect = SKRect.Create(x, y, width, height);
                        if (cell.Style is Style.AsOn or Style.ColumnHeading) canvas.DrawRect(rect, headingFill);
                        canvas.DrawRect(rect, rule);
                    }
                    ink.Color = cell.Style == Style.Alert ? SKColors.DarkRed : SKColors.Black;
                    var font = IsBold(cell.Style) ? bold : regular;
                    var align = Alignment(cell.Style);
                    var anchor = align == SKTextAlign.Right ? x + width - 2 : align == SKTextAlign.Center ? x + width / 2 : x + 2;
                    var value = cell.Value switch {
                        DateTime date when cell.Style == Style.AsOn => $"As on\n{date:dd-MM-yyyy} (₹)",
                        DateTime date when cell.Style is Style.LedgerDate or Style.DateHeading => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                        DateTime date => date.ToString("'CHITTA BOOK DATE 'dd-MM-yyyy", CultureInfo.InvariantCulture),
                        decimal amount when cell.Style is Style.Accounting or Style.BoldAccounting => ProfitLossStatement.Amount(amount),
                        decimal amount => ComparativeBalanceSheet.Amount(amount, cell.Style == Style.CheckAmount),
                        double amount => amount.ToString(cell.Style == Style.OpeningAmount ? "0.##" : "0.00", CultureInfo.InvariantCulture),
                        _ => cell.Value?.ToString() ?? ""
                    };
                    var lines = cell.Value is decimal or double ? [value] : ReportFiles.Wrap(value, width - 4, font);
                    float baseline = y + (cell.Style == Style.Title ? 14 : 12);
                    foreach (var line in lines)
                    {
                        if (tamilFont != null && shaper != null && line.Any(ch => ch is >= '\u0B80' and <= '\u0BFF' || ch == '₹'))
                        {
                            tamilFont.Embolden = IsBold(cell.Style);
                            canvas.DrawShapedText(shaper, line, anchor, baseline, align, tamilFont, ink);
                            baseline += 12;
                            continue;
                        }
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

    private static SKTypeface? TamilTypeface()
    {
        using var stream = typeof(RegisterLayout).Assembly.GetManifestResourceStream("BalanceSheet.NotoSansTamil.ttf");
        return stream != null ? SKTypeface.FromStream(stream) : SKFontManager.Default.MatchCharacter('த');
    }

    private byte[] Workbook(List<List<Row>> pages, float fontSize)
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
                string Address(int col) => $"{(char)('A' + col)}{rowNumber}";
                XElement StyledCell(int col, Style style) => new(ns + "c",
                    new XAttribute("r", Address(col)), new XAttribute("s", (int)style + 1));
                // Print engines read the outer border from the cells at the edges of a merge.
                for (var col = 0; col < row.FirstColumn; col++) element.Add(StyledCell(col, Style.Text));
                int column = row.FirstColumn;
                foreach (var cell in row.Cells)
                {
                    var address = Address(column);
                    if (cell.Span > 1 || cell.RowSpan > 1) merges.Add(new XElement(ns + "mergeCell",
                        new XAttribute("ref", address + ":" + (char)('A' + column + cell.Span - 1) + (rowNumber + cell.RowSpan - 1))));
                    var c = StyledCell(column, cell.Style);
                    if (cell.Value is decimal or double or int) c.Add(new XElement(ns + "v", cell.Value));
                    else if (cell.Value is DateTime date) c.Add(new XElement(ns + "v", date.ToOADate()));
                    else if (cell.Value != null) c.Add(new XAttribute("t", "inlineStr"),
                        new XElement(ns + "is", new XElement(ns + "t", cell.Value)));
                    element.Add(c);
                    if (HasBorder(cell.Style))
                        for (var i = 1; i < cell.Span; i++) element.Add(StyledCell(column + i, cell.Style));
                    column += cell.Span;
                }
                data.Add(element);
            }
        }
        var sheet = new XElement(ns + "worksheet",
            new XElement(ns + "sheetPr", new XElement(ns + "pageSetUpPr", new XAttribute("fitToPage", 1))),
            new XElement(ns + "sheetViews", new XElement(ns + "sheetView", new XAttribute("workbookViewId", 0), new XAttribute("showGridLines", 0))),
            new XElement(ns + "cols", widths.Select((w,i) => new XElement(ns + "col", new XAttribute("min", i + 1),
                new XAttribute("max", i + 1), new XAttribute("width", w / (5.55 * fontSize / 10)), new XAttribute("customWidth", 1)))),
            data, merges,
            new XElement(ns + "pageMargins", new XAttribute("left", left / 72), new XAttribute("right", paper == Paper.LandscapeA4 ? left / 72 : .5),
                new XAttribute("top", top / 72), new XAttribute("bottom", paper == Paper.LandscapeA4 ? .28 : .65), new XAttribute("header", 0), new XAttribute("footer", 0)),
            new XElement(ns + "pageSetup", new XAttribute("paperSize", paper == Paper.LandscapeLegal ? 5 : 9), new XAttribute("orientation", paper == Paper.PortraitA4 ? "portrait" : "landscape"), new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)));
        if (breaks.HasElements)
        {
            breaks.SetAttributeValue("count", pages.Count - 1);
            breaks.SetAttributeValue("manualBreakCount", pages.Count - 1);
            sheet.Add(breaks);
        }
        return SingleSheetWorkbook.CreateStyled(sheetName, sheet.ToString(), WorkbookStyles(ns, fontSize, paper));
    }

    private static string WorkbookStyles(XNamespace ns, float fontSize, Paper paper)
    {
        XElement Font(bool bold, bool alert = false) => new(ns + "font", bold ? new XElement(ns + "b") : null, alert ? new XElement(ns + "color", new XAttribute("rgb", "FF8B0000")) : null,
            new XElement(ns + "sz", new XAttribute("val", fontSize)), new XElement(ns + "name", new XAttribute("val", "Arial")));
        XElement Format(Style style) => new(ns + "xf",
            new XAttribute("numFmtId", style switch {
                Style.Accounting or Style.BoldAccounting => 168, Style.Date => 164, Style.LedgerDate or Style.DateHeading => 165, Style.AsOn => 166,
                Style.Amount or Style.BoldAmount or Style.CheckAmount => paper == Paper.LandscapeA4 ? 167 : 2, _ => 0 }),
            new XAttribute("fontId", style == Style.Alert ? 2 : IsBold(style) ? 1 : 0), new XAttribute("fillId", style is Style.AsOn or Style.ColumnHeading ? 2 : 0),
            new XAttribute("borderId", HasBorder(style) ? 1 : 0), new XAttribute("xfId", 0),
            new XAttribute("applyNumberFormat", 1), new XAttribute("applyFont", 1), new XAttribute("applyBorder", 1),
            new XAttribute("applyAlignment", 1), new XElement(ns + "alignment",
                new XAttribute("horizontal", Alignment(style).ToString().ToLowerInvariant()), new XAttribute("vertical", style is Style.Month or Style.Section ? "top" : "center"),
                new XAttribute("wrapText", style is Style.Accounting or Style.BoldAccounting or Style.Amount or Style.BoldAmount ? 0 : 1)));
        var standard = new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0),
            new XAttribute("fillId", 0), new XAttribute("borderId", 0));
        var styles = Enum.GetValues<Style>();
        return new XElement(ns + "styleSheet",
            new XElement(ns + "numFmts", new XAttribute("count", 5), new XElement(ns + "numFmt",
                new XAttribute("numFmtId", 164), new XAttribute("formatCode", "\"CHITTA BOOK DATE \"dd-mm-yyyy")),
                new XElement(ns + "numFmt", new XAttribute("numFmtId", 165), new XAttribute("formatCode", "dd-mm-yyyy")),
                new XElement(ns + "numFmt", new XAttribute("numFmtId", 166), new XAttribute("formatCode", "dd-mm-yyyy\" (₹)\"")),
                new XElement(ns + "numFmt", new XAttribute("numFmtId", 167), new XAttribute("formatCode", "[$-4009]#,##0.00")),
                new XElement(ns + "numFmt", new XAttribute("numFmtId", 168), new XAttribute("formatCode", "[$-4009]#,##0.00;([$-4009]#,##0.00);\"–\""))),
            new XElement(ns + "fonts", new XAttribute("count", 3), Font(false), Font(true), Font(true, true)),
            new XElement(ns + "fills", new XAttribute("count", 3), new[] { "none","gray125" }.Select(p =>
                new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", p)))),
                new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"), new XElement(ns + "fgColor", new XAttribute("rgb", "FFEFF2F3"))))),
            new XElement(ns + "borders", new XAttribute("count", 2), new XElement(ns + "border"),
                new XElement(ns + "border", new[] { "left","right","top","bottom" }.Select(side =>
                    new XElement(ns + side, new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD3D3D3")))))),
            new XElement(ns + "cellStyleXfs", new XAttribute("count", 1), standard),
            new XElement(ns + "cellXfs", new XAttribute("count", styles.Length + 1), standard, styles.Select(Format)),
            new XElement(ns + "cellStyles", new XAttribute("count", 1), new XElement(ns + "cellStyle",
                new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)))).ToString();
    }
}
