using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using SkiaSharp;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// What the member registers share: the A4 portrait page with its heading and footer, the line model and its
/// pagination, Indian amounts, ledger bands, totals, the abstract, signatures and the workbook styles. Each
/// register supplies its columns, its detail lines and where its amounts go. Every register starts with the
/// same four columns: Sl No, Member No, Per No and Member Name.
/// </summary>
internal static class MemberRegister
{
    // A4 portrait in points. Tables are 539 points wide between 28-point margins.
    internal const float PageWidth = 595.28f, PageHeight = 841.89f, Left = 28, Top = 28, TableWidth = 539;
    internal const float FooterRule = 810, BodyBottom = 802, HeaderRowHeight = 24, RowHeight = 13, Leading = 9.5f;
    internal const int NameColumn = 3;
    internal static readonly NumberFormatInfo Indian = IndianNumbers();
    // Numbers and Quick Look group this the Indian way (2,80,17,930.00); Excel reads any comma as a plain
    // thousands separator (28,017,930.00). A conditional [>=100000] format would be Indian in Excel, but
    // Numbers drops its decimals, so the plain code is the one that is right everywhere.
    private const string IndianExcelFormat = "#,##,##0.00";

    internal enum Kind { Ledger, Member, Movement, MemberTotal, LedgerTotal, GrandTotal, Spacer,
        AbstractHeading, AbstractHeader, AbstractRow, Note, Signatures, Empty }

    // Lines that share a Group are kept on one page: a member's lines, plus the ledger heading before the
    // first member and the ledger total after the last one, and the whole closing block.
    internal sealed record Line(Kind Kind, int Group)
    {
        public string? Label { get; init; }
        public int? Serial { get; init; }
        public string? MemberNo { get; init; }
        public string? PerNo { get; init; }
        public string? Name { get; init; }
        public double? Opening { get; init; }
        public DateTime? Date { get; init; }
        public double? Increase { get; init; }
        public double? Decrease { get; init; }
        public double? Closing { get; init; }
        // Further text cells of a list register, by column; null where a column has no text.
        public string?[]? Texts { get; init; }
    }

    internal sealed record Heading(string Society, string? Address, string Title, string Period, string Branch, string?[] Signatures)
    {
        internal static Heading Create(string society, string? address, string title, string period, string branch,
            string? first, string? second, string? third) =>
            new(society.Trim(), string.IsNullOrWhiteSpace(address) ? null : address.Trim(), title, period, branch,
                [first?.Trim(), second?.Trim(), third?.Trim()]);
    }

    /// <summary>
    /// One register's columns. Widths are PDF points adding up to <see cref="TableWidth"/>; SheetWidths are Excel
    /// character widths. Labels break with '\n' in the PDF and with a space in the workbook. Align places each
    /// heading (a right-aligned heading is an amount column). Totals and abstract rows put their label across the
    /// columns before FirstAmount. NoteCell holds "Amounts in Rupees" in the workbook; SignatureCells place the
    /// three signatures there, ruled above unless the cells touch (SignatureRules false), where the rules would
    /// run into one line. A Landscape register is A4 landscape, its widths adding up to <see cref="LandscapeTableWidth"/>.
    /// Note is the remark at the right of the period line; a register with no amounts passes null.
    /// </summary>
    internal sealed record Layout(string Sheet, float[] Widths, double[] SheetWidths, string[] Labels, SKTextAlign[] Align,
        int FirstAmount, (int Column, int Span, string Label)[] AbstractHeader, (int Column, int Span) NoteCell,
        (int Column, int Span)[] SignatureCells, bool SignatureRules = true, bool Landscape = false,
        string? Note = "Amounts in Rupees");

    // A4 landscape keeps the 28-point margins: 842 - 2 x 28.
    internal const float LandscapeTableWidth = 786;

    internal static IEnumerable<(decimal Id, string Name, List<rptMemberTrn> Rows)> Ledgers(IEnumerable<rptMemberTrn> rows) =>
        rows.GroupBy(r => r.Led_Id)
            .Select(g => (Id: g.Key, Name: g.Select(r => r.Led_Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "", Rows: g.ToList()))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Id);

    // Member numbers mix widths ("003129", "04496"); order them by value, keeping the printed text.
    internal static IEnumerable<(decimal Id, rptMemberTrn First, List<rptMemberTrn> Rows)> Members(IEnumerable<rptMemberTrn> rows) =>
        rows.GroupBy(r => r.Mem_Id)
            .Select(g => (Id: g.Key, First: g.First(), Rows: g.ToList()))
            .OrderBy(m => MemberNumber(m.First.MemberNo).Numeric ? 0 : 1)
            .ThenBy(m => MemberNumber(m.First.MemberNo).Value)
            .ThenBy(m => m.First.MemberNo?.Trim(), StringComparer.Ordinal)
            .ThenBy(m => m.Id);

    // The same order for any row that carries a member number.
    internal static IEnumerable<T> ByMemberNo<T>(IEnumerable<T> rows, Func<T, string?> memberNo, Func<T, decimal> id) =>
        rows.OrderBy(r => MemberNumber(memberNo(r)).Numeric ? 0 : 1)
            .ThenBy(r => MemberNumber(memberNo(r)).Value)
            .ThenBy(r => memberNo(r)?.Trim(), StringComparer.Ordinal)
            .ThenBy(id);

    internal static (bool Numeric, ulong Value) MemberNumber(string? number) =>
        ulong.TryParse(number?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? (true, value) : (false, 0);

    internal static string Members(int count) => count == 1 ? "1 member" : count.ToString("N0", Indian) + " members";

    internal static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static NumberFormatInfo IndianNumbers()
    {
        var format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        format.NumberGroupSizes = [3, 2];
        return format;
    }

    internal static string Amount(double value) => value.ToString("N2", Indian);

    // Detail lines leave zero blank; totals and balances always print.
    internal static string Amount(double? value, bool always) =>
        value is not { } v || (v == 0 && !always) ? "" : Amount(v);

    // ---------------------------------------------------------------------------------------------
    // PDF
    // ---------------------------------------------------------------------------------------------

    internal sealed class Fonts : IDisposable
    {
        private readonly SKTypeface regularFace = SKTypeface.FromFamilyName("Arial");
        private readonly SKTypeface boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        private readonly SKTypeface italicFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Italic);
        public readonly SKFont Body, Bold, Italic, Society, Title, Small, SmallItalic, Footer;
        public Fonts()
        {
            Body = new(regularFace, 8); Bold = new(boldFace, 8); Italic = new(italicFace, 8);
            Society = new(boldFace, 13); Title = new(boldFace, 11); Small = new(regularFace, 8.5f);
            SmallItalic = new(italicFace, 7.5f); Footer = new(regularFace, 7);
        }
        public void Dispose()
        {
            foreach (var font in new[] { Body, Bold, Italic, Society, Title, Small, SmallItalic, Footer }) font.Dispose();
            regularFace.Dispose(); boldFace.Dispose(); italicFace.Dispose();
        }
    }

    internal sealed class Ink : IDisposable
    {
        public readonly SKPaint Text = new() { Color = SKColors.Black, IsAntialias = true };
        public readonly SKPaint Muted = new() { Color = new SKColor(0x5F, 0x6B, 0x76), IsAntialias = true };
        public readonly SKPaint HeaderFill = new() { Color = new SKColor(0xE9, 0xEE, 0xF3) };
        public readonly SKPaint BandFill = new() { Color = new SKColor(0xF3, 0xF5, 0xF7) };
        public readonly SKPaint GrandFill = new() { Color = new SKColor(0xDC, 0xE3, 0xEA) };
        public readonly SKPaint Strong = new() { Color = new SKColor(0x5F, 0x6B, 0x76), StrokeWidth = .6f, Style = SKPaintStyle.Stroke };
        public readonly SKPaint Medium = new() { Color = new SKColor(0x9A, 0xA5, 0xB1), StrokeWidth = .6f, Style = SKPaintStyle.Stroke };
        public readonly SKPaint Light = new() { Color = new SKColor(0xD5, 0xDA, 0xE0), StrokeWidth = .4f, Style = SKPaintStyle.Stroke };
        public readonly SKPaint Dark = new() { Color = new SKColor(0x33, 0x3D, 0x47), StrokeWidth = 1, Style = SKPaintStyle.Stroke };
        public void Dispose()
        {
            foreach (var paint in new[] { Text, Muted, HeaderFill, BandFill, GrandFill, Strong, Medium, Light, Dark }) paint.Dispose();
        }
    }

    internal delegate void DrawAmounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always);
    internal delegate void DrawDetail(SKCanvas canvas, Line line, Line? next, float y, float height);

    internal sealed class Pdf : IDisposable
    {
        public Fonts Fonts { get; } = new();
        public Ink Ink { get; } = new();
        public float[] X { get; }
        // This register's page. Inside Pdf these hide the portrait constants of the same names; a landscape page
        // keeps the same margins and the same gaps above and below the footer rule.
        public float PageWidth { get; }
        public float PageHeight { get; }
        public float TableWidth { get; }
        public float FooterRule { get; }
        public float BodyBottom { get; }
        /// <summary>The right edge of the table.</summary>
        public float Right => Left + TableWidth;
        private readonly Heading heading;
        private readonly Layout layout;
        private readonly List<string> societyLines;
        private readonly float nameWidth;
        private Func<Line, float?>? measure;

        public Pdf(Heading heading, Layout layout)
        {
            (PageWidth, PageHeight, TableWidth) = layout.Landscape
                ? (MemberRegister.PageHeight, MemberRegister.PageWidth, LandscapeTableWidth)
                : (MemberRegister.PageWidth, MemberRegister.PageHeight, MemberRegister.TableWidth);
            FooterRule = PageHeight - (MemberRegister.PageHeight - MemberRegister.FooterRule);
            BodyBottom = FooterRule - (MemberRegister.FooterRule - MemberRegister.BodyBottom);
            if (Math.Abs(layout.Widths.Sum() - TableWidth) > .01f)
                throw new ArgumentException($"Register columns must be {TableWidth} points wide.", nameof(layout));
            this.heading = heading;
            this.layout = layout;
            X = new float[layout.Widths.Length + 1];
            X[0] = Left;
            for (var i = 0; i < layout.Widths.Length; i++) X[i + 1] = X[i] + layout.Widths[i];
            societyLines = ReportFiles.Wrap(heading.Society, TableWidth, Fonts.Society);
            nameWidth = layout.Widths[Math.Min(NameColumn, layout.Widths.Length - 1)] - 6;
        }

        public void Dispose()
        {
            Fonts.Dispose();
            Ink.Dispose();
        }

        /// <summary>Text wrapped to fit a column, in the body font; one empty line for no text.</summary>
        public List<string> Wrap(string? text, int column)
        {
            var lines = ReportFiles.Wrap(text ?? "", layout.Widths[column] - 6, Fonts.Body);
            return lines.Count == 0 ? [""] : lines;
        }

        private float HeightOf(Line line) => measure?.Invoke(line) ?? line.Kind switch
        {
            Kind.Member => RowHeight + (ReportFiles.Wrap(line.Name ?? "", nameWidth, Fonts.Body).Count - 1) * Leading,
            Kind.Movement or Kind.MemberTotal => RowHeight,
            Kind.Ledger or Kind.LedgerTotal or Kind.GrandTotal or Kind.AbstractHeading or Kind.Note => 16,
            Kind.AbstractHeader => 22,
            Kind.AbstractRow => 14,
            Kind.Spacer => 10,
            Kind.Signatures => 58,
            Kind.Empty => 28,
            _ => RowHeight
        };

        // Header: society, address, title, period, rule, then the column heading row. Same on every page,
        // except that a page holding only the closing block (abstract, note, signatures) has no column row.
        internal float DrawHeading(SKCanvas? canvas, bool columns = true)
        {
            float baseline = Top + 11;
            foreach (var line in societyLines)
            {
                canvas?.DrawText(line, PageWidth / 2, baseline, SKTextAlign.Center, Fonts.Society, Ink.Text);
                baseline += 15;
            }
            baseline -= 15;
            if (heading.Address != null)
            {
                baseline += 13;
                canvas?.DrawText(heading.Address, PageWidth / 2, baseline, SKTextAlign.Center, Fonts.Small, Ink.Muted);
            }
            baseline += 16;
            canvas?.DrawText(heading.Title.ToUpperInvariant(), PageWidth / 2, baseline, SKTextAlign.Center, Fonts.Title, Ink.Text);
            baseline += 13;
            canvas?.DrawText(heading.Period, PageWidth / 2, baseline, SKTextAlign.Center, Fonts.Small, Ink.Text);
            if (layout.Note != null)
                canvas?.DrawText(layout.Note, Left + TableWidth, baseline, SKTextAlign.Right, Fonts.SmallItalic, Ink.Muted);
            var rule = baseline + 6;
            canvas?.DrawLine(Left, rule, Left + TableWidth, rule, Ink.Dark);
            var top = rule + 6;
            if (!columns) return top;
            if (canvas != null) HeaderCells(canvas, top, HeaderRowHeight, layout.Labels.Select((l, i) => (i, 1, l)).ToArray());
            return top + HeaderRowHeight;
        }

        private void HeaderCells(SKCanvas canvas, float top, float height, (int Column, int Span, string Label)[] cells)
        {
            canvas.DrawRect(SKRect.Create(Left, top, TableWidth, height), Ink.HeaderFill);
            foreach (var (column, span, label) in cells)
            {
                var left = X[column];
                var width = X[column + span] - left;
                canvas.DrawRect(SKRect.Create(left, top, width, height), Ink.Medium);
                var parts = label.Split('\n');
                var baseline = top + height / 2 - (parts.Length - 1) * Leading / 2 + 3;
                foreach (var part in parts)
                {
                    Text(canvas, part, left, width, baseline, layout.Align[column], Fonts.Bold, Ink.Text);
                    baseline += Leading;
                }
            }
        }

        public void Verticals(SKCanvas canvas, float y, float h, IEnumerable<int> inner)
        {
            canvas.DrawLine(X[0], y, X[0], y + h, Ink.Medium);
            canvas.DrawLine(X[^1], y, X[^1], y + h, Ink.Medium);
            foreach (var i in inner) canvas.DrawLine(X[i], y, X[i], y + h, Ink.Light);
        }

        public void Cell(SKCanvas canvas, string text, int column, float baseline, SKTextAlign align, SKFont font, SKPaint? paint = null) =>
            Text(canvas, text, X[column], layout.Widths[column], baseline, align, font, paint ?? Ink.Text);

        // Sl No, Member No, Per No and the member name, which wraps onto further lines.
        public void MemberCells(SKCanvas canvas, Line line, float baseline)
        {
            Cell(canvas, line.Serial?.ToString(CultureInfo.InvariantCulture) ?? "", 0, baseline, SKTextAlign.Center, Fonts.Body);
            Cell(canvas, line.MemberNo ?? "", 1, baseline, SKTextAlign.Left, Fonts.Body);
            Cell(canvas, line.PerNo ?? "", 2, baseline, SKTextAlign.Left, Fonts.Body);
            foreach (var part in ReportFiles.Wrap(line.Name ?? "", nameWidth, Fonts.Body))
            {
                Cell(canvas, part, NameColumn, baseline, SKTextAlign.Left, Fonts.Body);
                baseline += Leading;
            }
        }

        /// <summary>Left-aligned text that wraps onto further lines of its column.</summary>
        public void WrappedCell(SKCanvas canvas, string? text, int column, float baseline)
        {
            foreach (var part in Wrap(text, column))
            {
                Cell(canvas, part, column, baseline, SKTextAlign.Left, Fonts.Body);
                baseline += Leading;
            }
        }

        /// <summary>The height of a member line whose name and the given columns wrap.</summary>
        public float WrappedHeight(Line line, params int[] columns) =>
            RowHeight + (columns.Select(c => Wrap(c == NameColumn ? line.Name : line.Texts?[c], c).Count).Append(1).Max() - 1) * Leading;

        /// <summary>
        /// Draws every page. The register draws its own detail lines; everything else is drawn here. Height gives the
        /// register's own height for a line, or null for the usual one.
        /// </summary>
        public byte[] Write(List<Line> lines, DrawAmounts amounts, DrawDetail detail, Func<Line, float?>? height = null)
        {
            measure = height;
            var pages = Paginate(lines, HeightOf, DrawHeading(null), BodyBottom);
            using var stream = new MemoryStream();
            var metadata = SKDocumentPdfMetadata.Default;
            metadata.Title = heading.Title;
            metadata.Author = heading.Society;
            metadata.Creator = "Infin8 Coapp";
            metadata.Creation = DateTime.Now;
            metadata.Modified = DateTime.Now;
            var generated = DateTime.Now.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
            using (var document = SKDocument.CreatePdf(stream, metadata))
            {
                for (var p = 0; p < pages.Count; p++)
                {
                    var canvas = document.BeginPage(PageWidth, PageHeight);
                    var page = pages[p];
                    var y = DrawHeading(canvas, page.Any(l => l.Kind is Kind.Ledger or Kind.Member or Kind.Movement
                        or Kind.MemberTotal or Kind.LedgerTotal or Kind.Empty));
                    for (var i = 0; i < page.Count; i++)
                    {
                        var line = page[i];
                        var h = HeightOf(line);
                        if (!DrawShared(canvas, line, y, h, amounts))
                            detail(canvas, line, i + 1 < page.Count ? page[i + 1] : null, y, h);
                        y += h;
                    }
                    canvas.DrawLine(Left, FooterRule, Left + TableWidth, FooterRule, Ink.Medium);
                    canvas.DrawText($"Generated on {generated} · Branch {heading.Branch}", Left, FooterRule + 11, SKTextAlign.Left, Fonts.Footer, Ink.Muted);
                    canvas.DrawText(heading.Title, PageWidth / 2, FooterRule + 11, SKTextAlign.Center, Fonts.Footer, Ink.Muted);
                    canvas.DrawText($"Page {p + 1} of {pages.Count}", Left + TableWidth, FooterRule + 11, SKTextAlign.Right, Fonts.Footer, Ink.Muted);
                    document.EndPage();
                }
                document.Close();
            }
            return stream.ToArray();
        }

        private bool DrawShared(SKCanvas canvas, Line line, float y, float h, DrawAmounts amounts)
        {
            var amountColumns = Enumerable.Range(layout.FirstAmount, layout.Widths.Length - layout.FirstAmount);
            switch (line.Kind)
            {
                case Kind.Ledger:
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), Ink.BandFill);
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), Ink.Medium);
                    Fonts.Bold.Size = 8.5f;
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + h / 2 + 3, SKTextAlign.Left, Fonts.Bold, Ink.Text, 5);
                    Fonts.Bold.Size = 8;
                    return true;
                case Kind.LedgerTotal:
                case Kind.GrandTotal:
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), line.Kind == Kind.GrandTotal ? Ink.GrandFill : Ink.HeaderFill);
                    Verticals(canvas, y, h, amountColumns);
                    canvas.DrawLine(Left, y, Left + TableWidth, y, Ink.Strong);
                    canvas.DrawLine(Left, y + 1.8f, Left + TableWidth, y + 1.8f, Ink.Strong);
                    canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, Ink.Strong);
                    Text(canvas, line.Label ?? "", X[0], X[layout.FirstAmount] - X[0], y + h / 2 + 3.5f, SKTextAlign.Left, Fonts.Bold, Ink.Text, 5);
                    amounts(canvas, line, y + h / 2 + 3.5f, Fonts.Bold, true);
                    return true;
                case Kind.Spacer:
                    return true;
                case Kind.AbstractHeading:
                    Fonts.Bold.Size = 9;
                    canvas.DrawText((line.Label ?? "").ToUpperInvariant(), Left, y + 12, SKTextAlign.Left, Fonts.Bold, Ink.Text);
                    Fonts.Bold.Size = 8;
                    return true;
                case Kind.AbstractHeader:
                    HeaderCells(canvas, y, h, layout.AbstractHeader);
                    return true;
                case Kind.AbstractRow:
                    Verticals(canvas, y, h, amountColumns);
                    canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, Ink.Light);
                    Text(canvas, line.Label ?? "", X[0], X[layout.FirstAmount] - X[0], y + h / 2 + 3, SKTextAlign.Left, Fonts.Body, Ink.Text, 5);
                    amounts(canvas, line, y + h / 2 + 3, Fonts.Body, true);
                    return true;
                case Kind.Note:
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + 11, SKTextAlign.Left, Fonts.SmallItalic, Ink.Muted, 0);
                    return true;
                case Kind.Signatures:
                    float[] centres = [Left + 75, PageWidth / 2, Left + TableWidth - 75];
                    for (var s = 0; s < 3; s++)
                    {
                        if (string.IsNullOrEmpty(heading.Signatures[s])) continue;
                        canvas.DrawLine(centres[s] - 65, y + h - 18, centres[s] + 65, y + h - 18, Ink.Strong);
                        canvas.DrawText(heading.Signatures[s], centres[s], y + h - 7, SKTextAlign.Center, Fonts.Bold, Ink.Text);
                    }
                    return true;
                case Kind.Empty:
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + 16, SKTextAlign.Center, Fonts.Italic, Ink.Muted);
                    return true;
                default:
                    return false;
            }
        }
    }

    internal static void Text(SKCanvas canvas, string text, float left, float width, float baseline, SKTextAlign align,
        SKFont font, SKPaint paint, float padding = 3)
    {
        if (string.IsNullOrEmpty(text)) return;
        var available = Math.Max(1, width - 2 * padding);
        var measured = font.MeasureText(text);
        font.ScaleX = measured > available ? available / measured : 1;
        var anchor = align == SKTextAlign.Right ? left + width - padding : align == SKTextAlign.Center ? left + width / 2 : left + padding;
        canvas.DrawText(text, anchor, baseline, align, font, paint);
        font.ScaleX = 1;
    }

    private static List<List<Line>> Paginate(List<Line> lines, Func<Line, float> heightOf, float bodyTop, float bodyBottom)
    {
        List<List<Line>> pages = [[]];
        float y = bodyTop;
        string? openLedger = null;
        void NewPage(Line upcoming)
        {
            pages.Add([]);
            y = bodyTop;
            // A ledger that runs on gets its heading again.
            if (openLedger != null && upcoming.Kind != Kind.Ledger)
            {
                var band = new Line(Kind.Ledger, upcoming.Group) { Label = openLedger + " (continued)" };
                pages[^1].Add(band);
                y += heightOf(band);
            }
        }

        for (var start = 0; start < lines.Count;)
        {
            var end = start;
            while (end < lines.Count && lines[end].Group == lines[start].Group) end++;
            var height = 0f;
            for (var i = start; i < end; i++) height += heightOf(lines[i]);
            if (pages[^1].Count > 0 && y + height > bodyBottom) NewPage(lines[start]);
            for (var i = start; i < end; i++)
            {
                var line = lines[i];
                // Only a block taller than a page reaches this split.
                if (pages[^1].Count > 0 && y + heightOf(line) > bodyBottom) NewPage(line);
                pages[^1].Add(line);
                y += heightOf(line);
                if (line.Kind == Kind.Ledger) openLedger = line.Label;
                if (line.Kind is Kind.LedgerTotal || (line.Kind == Kind.GrandTotal && openLedger != null)) openLedger = null;
            }
            start = end;
        }
        return pages;
    }

    // ---------------------------------------------------------------------------------------------
    // Workbook
    // ---------------------------------------------------------------------------------------------

    // Order matches the cellXfs written by Styles.
    internal enum X { Default, Society, Address, Title, Period, Note, HeadText, HeadAmount, Band, Text, Center, Date, Amount,
        SubLabel, SubAmount, TotalLabel, TotalAmount, GrandLabel, GrandAmount, Check, Signature, Heading, Serial, SignatureText }

    internal delegate void PutAmounts(Sheet sheet, XElement row, Line line, X style, X blank, bool always);

    /// <summary>
    /// The worksheet: rows 1 to 5 carry the heading, row 6 the column headings, frozen and repeated on every
    /// printed page. The register writes its own detail rows; everything else is written here.
    /// </summary>
    internal sealed class Sheet
    {
        private static readonly XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private readonly XElement data = new(ns + "sheetData");
        private readonly List<string> merges = [];
        private readonly Heading heading;
        private readonly Layout layout;
        private readonly int last;
        private int rowNumber;

        private readonly int frozenRows;

        public Sheet(Heading heading, Layout layout, int? customHeaderRows = null)
        {
            this.heading = heading;
            this.layout = layout;
            last = layout.Widths.Length - 1;
            Put(Row(20), 0, heading.Society, X.Society, last + 1);
            Put(Row(14), 0, heading.Address, X.Address, last + 1);
            Put(Row(18), 0, heading.Title.ToUpperInvariant(), X.Title, last + 1);
            Put(Row(14), 0, heading.Period, X.Period, last + 1);
            Put(Row(14), layout.NoteCell.Column, layout.Note, X.Note, layout.NoteCell.Span);
            frozenRows = 5 + (customHeaderRows ?? 1);
            if (customHeaderRows.HasValue) return;
            var columns = Row(30);
            for (var i = 0; i < layout.Labels.Length; i++)
                Put(columns, i, layout.Labels[i].Replace('\n', ' '), layout.Align[i] == SKTextAlign.Right ? X.HeadAmount : X.HeadText);
        }

        public XElement Row(double? height = null)
        {
            var row = new XElement(ns + "row", new XAttribute("r", ++rowNumber));
            if (height is { } h) row.Add(new XAttribute("ht", h), new XAttribute("customHeight", 1));
            data.Add(row);
            return row;
        }

        private static string Ref(int column, int row) => $"{(char)('A' + column)}{row}";

        public void Put(XElement row, int column, object? value, X style, int span = 1)
        {
            var r = (int)row.Attribute("r")!;
            if (span > 1) merges.Add($"{Ref(column, r)}:{Ref(column + span - 1, r)}");
            var cell = new XElement(ns + "c", new XAttribute("r", Ref(column, r)), new XAttribute("s", (int)style));
            switch (value)
            {
                case null: break;
                case double or decimal or float or long or short or int: cell.Add(new XElement(ns + "v", Convert.ToString(value, CultureInfo.InvariantCulture))); break;
                case DateTime date: cell.Add(new XElement(ns + "v", date.ToOADate().ToString(CultureInfo.InvariantCulture))); break;
                default:
                    cell.Add(new XAttribute("t", "inlineStr"), new XElement(ns + "is", new XElement(ns + "t",
                        new XAttribute(XNamespace.Xml + "space", "preserve"), value.ToString())));
                    break;
            }
            row.Add(cell);
            // Print engines read borders and fills from every cell of a merge.
            for (var i = 1; i < span; i++)
                row.Add(new XElement(ns + "c", new XAttribute("r", Ref(column + i, r)), new XAttribute("s", (int)style)));
        }

        public static object? Value(double? amount, bool always) => amount is { } v && (always || v != 0) ? v : null;

        // Sl No as a number; Member No and Per No as text, so leading zeros survive.
        public void MemberCells(XElement row, Line line)
        {
            Put(row, 0, line.Serial, X.Serial);
            Put(row, 1, line.MemberNo, X.Text);
            Put(row, 2, line.PerNo, X.Text);
            Put(row, NameColumn, line.Name, X.Text);
        }

        /// <summary>Writes a line every register draws the same way; false for the register's own detail lines.</summary>
        public bool PutShared(Line line, PutAmounts amounts)
        {
            switch (line.Kind)
            {
                case Kind.Ledger:
                    Put(Row(18), 0, line.Label, X.Band, last + 1);
                    return true;
                case Kind.LedgerTotal:
                case Kind.GrandTotal:
                {
                    var grand = line.Kind == Kind.GrandTotal;
                    var row = Row(18);
                    Put(row, 0, line.Label, grand ? X.GrandLabel : X.TotalLabel, layout.FirstAmount);
                    amounts(this, row, line, grand ? X.GrandAmount : X.TotalAmount, grand ? X.GrandLabel : X.TotalLabel, true);
                    return true;
                }
                case Kind.Spacer:
                    Row();
                    return true;
                case Kind.AbstractHeading:
                    Put(Row(18), 0, (line.Label ?? "").ToUpperInvariant(), X.Heading, layout.FirstAmount);
                    return true;
                case Kind.AbstractHeader:
                {
                    var row = Row(30);
                    foreach (var (column, span, label) in layout.AbstractHeader)
                        Put(row, column, label.Length == 0 ? null : label.Replace('\n', ' '),
                            layout.Align[column] == SKTextAlign.Right ? X.HeadAmount : X.HeadText, span);
                    return true;
                }
                case Kind.AbstractRow:
                {
                    var row = Row();
                    Put(row, 0, line.Label, X.Text, layout.FirstAmount);
                    amounts(this, row, line, X.Amount, X.Center, true);
                    return true;
                }
                case Kind.Note:
                    Put(Row(18), 0, line.Label, X.Check, last + 1);
                    return true;
                case Kind.Signatures:
                {
                    Row(36);
                    var row = Row(16);
                    for (var s = 0; s < 3; s++)
                    {
                        var (column, span) = layout.SignatureCells[s];
                        var style = string.IsNullOrEmpty(heading.Signatures[s]) ? X.Default : layout.SignatureRules ? X.Signature : X.SignatureText;
                        Put(row, column, heading.Signatures[s], style, span);
                    }
                    return true;
                }
                case Kind.Empty:
                    Put(Row(24), 0, line.Label, X.Check, last + 1);
                    return true;
                default:
                    return false;
            }
        }

        public byte[] Build(IEnumerable<int>? pageBreaks = null)
        {
            var sheet = new XElement(ns + "worksheet",
                new XElement(ns + "sheetPr", new XElement(ns + "pageSetUpPr", new XAttribute("fitToPage", 1))),
                new XElement(ns + "sheetViews", new XElement(ns + "sheetView", new XAttribute("showGridLines", 0), new XAttribute("workbookViewId", 0),
                    new XElement(ns + "pane", new XAttribute("ySplit", frozenRows), new XAttribute("topLeftCell", $"A{frozenRows + 1}"),
                        new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")),
                    new XElement(ns + "selection", new XAttribute("pane", "bottomLeft"), new XAttribute("activeCell", $"A{frozenRows + 1}"), new XAttribute("sqref", $"A{frozenRows + 1}")))),
                new XElement(ns + "sheetFormatPr", new XAttribute("defaultRowHeight", 15)),
                new XElement(ns + "cols", layout.SheetWidths.Select((w, i) => new XElement(ns + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1),
                    new XAttribute("width", w), new XAttribute("customWidth", 1)))),
                data);
            if (merges.Count > 0)
                sheet.Add(new XElement(ns + "mergeCells", new XAttribute("count", merges.Count),
                    merges.Select(m => new XElement(ns + "mergeCell", new XAttribute("ref", m)))));
            sheet.Add(
                new XElement(ns + "printOptions", new XAttribute("horizontalCentered", 1)),
                new XElement(ns + "pageMargins", new XAttribute("left", .4), new XAttribute("right", .4), new XAttribute("top", .5),
                    new XAttribute("bottom", .6), new XAttribute("header", .2), new XAttribute("footer", .3)),
                new XElement(ns + "pageSetup", new XAttribute("paperSize", 9), new XAttribute("orientation", layout.Landscape ? "landscape" : "portrait"),
                    new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)),
                new XElement(ns + "headerFooter", new XElement(ns + "oddFooter",
                    $"&L&8Generated &D &T · Branch {heading.Branch}&C&8{heading.Title.Replace("&", "&&")}&R&8Page &P of &N")));
            if (pageBreaks != null)
            {
                var breaks = pageBreaks.Where(i => i > 0).Order().ToList();
                if (breaks.Count > 0)
                    sheet.Add(new XElement(ns + "rowBreaks", new XAttribute("count", breaks.Count),
                        new XAttribute("manualBreakCount", breaks.Count), breaks.Select(i => new XElement(ns + "brk",
                            new XAttribute("id", 5 + i), new XAttribute("max", 16383), new XAttribute("man", 1)))));
            }
            return SingleSheetWorkbook.CreateStyled(layout.Sheet, sheet.ToString(SaveOptions.DisableFormatting), Styles(), $"$1:${frozenRows}");
        }

        private static string Styles()
        {
            const string Muted = "FF5F6B76";
            XElement Font(double size, bool bold = false, bool italic = false, string? color = null) => new(ns + "font",
                bold ? new XElement(ns + "b") : null, italic ? new XElement(ns + "i") : null,
                new XElement(ns + "sz", new XAttribute("val", size)),
                color == null ? null : new XElement(ns + "color", new XAttribute("rgb", color)),
                new XElement(ns + "name", new XAttribute("val", "Arial")));
            XElement Fill(string? rgb) => new(ns + "fill", rgb == null
                ? new XElement(ns + "patternFill", new XAttribute("patternType", "none"))
                : new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                    new XElement(ns + "fgColor", new XAttribute("rgb", rgb)), new XElement(ns + "bgColor", new XAttribute("indexed", 64))));
            XElement Side(string name, string? rgb) => rgb == null ? new(ns + name)
                : new(ns + name, new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", rgb)));
            XElement Border(string? all, string? top = null) => new(ns + "border",
                Side("left", all), Side("right", all), Side("top", top ?? all), Side("bottom", all), new XElement(ns + "diagonal"));
            // font: 0 body, 1 bold, 2 society, 3 title, 4 muted, 5 muted italic.
            // fill: 2 heading/total, 3 ledger band, 4 grand total. border: 1 light grid, 2 heading grid, 3 signature line.
            XElement Xf(int format, int font, int fill, int border, string? horizontal, bool wrap = false) => new(ns + "xf",
                new XAttribute("numFmtId", format), new XAttribute("fontId", font), new XAttribute("fillId", fill),
                new XAttribute("borderId", border), new XAttribute("xfId", 0), new XAttribute("applyNumberFormat", 1),
                new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1), new XAttribute("applyAlignment", 1),
                new XElement(ns + "alignment", horizontal == null ? null : new XAttribute("horizontal", horizontal),
                    new XAttribute("vertical", "center"), wrap ? new XAttribute("wrapText", 1) : null));
            var formats = new Dictionary<X, XElement>
            {
                [X.Default] = Xf(0, 0, 0, 0, null),
                [X.Society] = Xf(0, 2, 0, 0, "center"),
                [X.Address] = Xf(0, 4, 0, 0, "center"),
                [X.Title] = Xf(0, 3, 0, 0, "center"),
                [X.Period] = Xf(0, 0, 0, 0, "center"),
                [X.Note] = Xf(0, 5, 0, 0, "right"),
                [X.HeadText] = Xf(0, 1, 2, 2, "center", true),
                [X.HeadAmount] = Xf(0, 1, 2, 2, "right", true),
                [X.Band] = Xf(0, 1, 3, 2, "left"),
                [X.Text] = Xf(49, 0, 0, 1, "left", true),
                [X.Center] = Xf(0, 0, 0, 1, "center"),
                [X.Date] = Xf(165, 0, 0, 1, "center"),
                [X.Amount] = Xf(164, 0, 0, 1, "right"),
                [X.SubLabel] = Xf(0, 5, 0, 1, "right"),
                [X.SubAmount] = Xf(164, 1, 0, 1, "right"),
                [X.TotalLabel] = Xf(0, 1, 2, 2, "left"),
                [X.TotalAmount] = Xf(164, 1, 2, 2, "right"),
                [X.GrandLabel] = Xf(0, 1, 4, 2, "left"),
                [X.GrandAmount] = Xf(164, 1, 4, 2, "right"),
                [X.Check] = Xf(0, 5, 0, 0, "left"),
                [X.Signature] = Xf(0, 1, 0, 3, "center"),
                [X.Heading] = Xf(0, 1, 0, 0, "left"),
                [X.Serial] = Xf(1, 0, 0, 1, "center"),
                [X.SignatureText] = Xf(0, 1, 0, 0, "center")
            };
            return new XElement(ns + "styleSheet",
                new XElement(ns + "numFmts", new XAttribute("count", 2),
                    new XElement(ns + "numFmt", new XAttribute("numFmtId", 164), new XAttribute("formatCode", IndianExcelFormat)),
                    new XElement(ns + "numFmt", new XAttribute("numFmtId", 165), new XAttribute("formatCode", "dd-mm-yyyy"))),
                new XElement(ns + "fonts", new XAttribute("count", 6), Font(9), Font(9, bold: true), Font(13, bold: true),
                    Font(11, bold: true), Font(9, color: Muted), Font(9, italic: true, color: Muted)),
                new XElement(ns + "fills", new XAttribute("count", 5), Fill(null),
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "gray125"))),
                    Fill("FFE9EEF3"), Fill("FFF3F5F7"), Fill("FFDCE3EA")),
                new XElement(ns + "borders", new XAttribute("count", 4), Border(null), Border("FFD5DAE0"), Border("FF8A949E"),
                    new XElement(ns + "border", Side("left", null), Side("right", null), Side("top", Muted), Side("bottom", null), new XElement(ns + "diagonal"))),
                new XElement(ns + "cellStyleXfs", new XAttribute("count", 1), new XElement(ns + "xf", new XAttribute("numFmtId", 0),
                    new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0))),
                new XElement(ns + "cellXfs", new XAttribute("count", formats.Count), Enum.GetValues<X>().Select(x => formats[x])),
                new XElement(ns + "cellStyles", new XAttribute("count", 1), new XElement(ns + "cellStyle",
                    new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)))).ToString(SaveOptions.DisableFormatting);
        }
    }
}
