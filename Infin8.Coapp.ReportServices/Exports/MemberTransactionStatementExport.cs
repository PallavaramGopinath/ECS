using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using SkiaSharp;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Date-wise member statement for share capital (Trn_Type 3), suspense creditors (2) and suspense debtors (1).
/// A member with no movement takes one line. Each movement date adds a line, and a member total follows only
/// when there are several dates. One line model feeds both formats, so the PDF and the workbook always carry
/// the same lines and totals.
/// </summary>
public static class MemberTransactionStatementExport
{
    // A4 portrait in points. The table is 539 points wide between 28-point margins.
    private const float PageWidth = 595.28f, PageHeight = 841.89f, Left = 28, Top = 28;
    private const float FooterRule = 810, BodyBottom = 802, HeaderRowHeight = 24, RowHeight = 13, Leading = 9.5f;
    // Sl No, Member No, Per No, Member Name, Opening, Date, increase, decrease, Closing.
    private static readonly float[] Widths = [24, 44, 42, 129, 66, 50, 60, 60, 64];
    private static readonly float TableWidth = Widths.Sum();
    private static readonly NumberFormatInfo Indian = IndianNumbers();
    // Numbers and Quick Look group this the Indian way (2,80,17,930.00); Excel reads any comma as a plain
    // thousands separator (28,017,930.00). A conditional [>=100000] format would be Indian in Excel, but
    // Numbers drops its decimals, so the plain code is the one that is right everywhere.
    private const string IndianExcelFormat = "#,##,##0.00";

    private enum Kind { Ledger, Member, Movement, MemberTotal, LedgerTotal, GrandTotal, Spacer,
        AbstractHeading, AbstractHeader, AbstractRow, Check, Signatures, Empty }

    // Lines that share a Group are kept on one page: a member's lines, plus the ledger heading before the
    // first member and the ledger total after the last one, and the whole closing block.
    private sealed record Line(Kind Kind, int Group)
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
    }

    // Increase is the column that raises the balance: receipts for share capital and creditors,
    // payments for debtors. It is printed first, as in MemberTransaction.rdlc.
    private sealed record Labels(string Title, string Sheet, string Increase, string Decrease);

    private sealed record Heading(string Society, string? Address, string Title, string Period, string Branch,
        Labels Labels, string?[] Signatures);

    public static byte[] Write(string format, int trnType, string society, string? address, string branch,
        DateTime from, DateTime to, IReadOnlyList<rptMemberTrn> rows,
        string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var labels = trnType switch
        {
            3 => new Labels("Member Share Capital Statement — Date-wise", "Share Capital", "Receipts", "Payments"),
            2 => new Labels("Member Suspense Creditors Statement — Date-wise", "Suspense Creditors", "Receipts", "Payments"),
            1 => new Labels("Member Suspense Debtors Statement — Date-wise", "Suspense Debtors", "Payments", "Receipts"),
            _ => throw new ArgumentOutOfRangeException(nameof(trnType), "Only Trn_Type 1, 2 and 3 have a date-wise statement.")
        };
        var heading = new Heading(society.Trim(), string.IsNullOrWhiteSpace(address) ? null : address.Trim(), labels.Title,
            $"For the period {from:dd-MM-yyyy} to {to:dd-MM-yyyy}", branch, labels,
            [firstSignature?.Trim(), secondSignature?.Trim(), thirdSignature?.Trim()]);
        var lines = BuildLines(trnType, from, to, rows, heading);
        return format switch
        {
            "pdf" => Pdf(heading, lines),
            "xlsx" => Workbook(heading, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    private static List<Line> BuildLines(int trnType, DateTime from, DateTime to, IReadOnlyList<rptMemberTrn> rows, Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No balances or transactions for {from:dd-MM-yyyy} to {to:dd-MM-yyyy}." });
            return lines;
        }

        double Up(rptMemberTrn r) => trnType == 1 ? r.Pmt_Amt : r.Rpt_Amt;
        double Down(rptMemberTrn r) => trnType == 1 ? r.Rpt_Amt : r.Pmt_Amt;
        var ledgers = rows.GroupBy(r => r.Led_Id)
            .Select(g => (Id: g.Key, Name: g.Select(r => r.Led_Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "", Rows: g.ToList()))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Id).ToList();
        int group = 0;
        List<(string Name, int Members, double Opening, double Increase, double Decrease, double Closing)> abstracts = [];

        foreach (var ledger in ledgers)
        {
            lines.Add(new(Kind.Ledger, group + 1) { Label = ledger.Name });
            int serial = 0;
            double opening = 0, increase = 0, decrease = 0, closing = 0;
            var members = ledger.Rows.GroupBy(r => r.Mem_Id)
                .Select(g => (Id: g.Key, First: g.First(), Rows: g.ToList()))
                .OrderBy(m => MemberNumber(m.First.MemberNo).Numeric ? 0 : 1)
                .ThenBy(m => MemberNumber(m.First.MemberNo).Value)
                .ThenBy(m => m.First.MemberNo?.Trim(), StringComparer.Ordinal)
                .ThenBy(m => m.Id);
            foreach (var member in members)
            {
                group++;
                // Opening rows carry only Amt_OB; period rows only receipts and payments.
                var memberOpening = Round(member.Rows.Sum(r => r.Amt_OB));
                var moves = member.Rows.Where(r => r.Rpt_Amt != 0 || r.Pmt_Amt != 0).GroupBy(r => r.Trn_Date.Date).OrderBy(d => d.Key)
                    .Select(d => (Date: d.Key, Up: Round(d.Sum(Up)), Down: Round(d.Sum(Down)))).ToList();
                var balance = memberOpening;
                var first = new Line(Kind.Member, group)
                {
                    Serial = ++serial, MemberNo = member.First.MemberNo?.Trim(), PerNo = member.First.PerNo?.Trim(),
                    Name = member.First.MemberName?.Trim(), Opening = memberOpening
                };
                if (moves.Count == 0) lines.Add(first with { Closing = balance });
                for (var i = 0; i < moves.Count; i++)
                {
                    balance = Round(balance + moves[i].Up - moves[i].Down);
                    var line = i == 0 ? first : new Line(Kind.Movement, group);
                    lines.Add(line with { Date = moves[i].Date, Increase = moves[i].Up, Decrease = moves[i].Down, Closing = balance });
                }
                double memberUp = Round(moves.Sum(m => m.Up)), memberDown = Round(moves.Sum(m => m.Down));
                if (moves.Count > 1)
                    lines.Add(new(Kind.MemberTotal, group)
                    {
                        Label = "Member total", Opening = memberOpening, Increase = memberUp, Decrease = memberDown, Closing = balance
                    });
                opening += memberOpening; increase += memberUp; decrease += memberDown; closing += balance;
            }
            abstracts.Add((ledger.Name, serial, Round(opening), Round(increase), Round(decrease), Round(closing)));
            var single = ledgers.Count == 1;
            lines.Add(new(single ? Kind.GrandTotal : Kind.LedgerTotal, group)
            {
                Label = $"{(single ? "Grand total" : "Total")} — {ledger.Name} ({Members(serial)})",
                Opening = Round(opening), Increase = Round(increase), Decrease = Round(decrease), Closing = Round(closing)
            });
        }

        group++;
        double o = Round(abstracts.Sum(a => a.Opening)), up = Round(abstracts.Sum(a => a.Increase)),
            down = Round(abstracts.Sum(a => a.Decrease)), c = Round(abstracts.Sum(a => a.Closing));
        lines.Add(new(Kind.Spacer, group));
        if (abstracts.Count > 1)
        {
            lines.Add(new(Kind.AbstractHeading, group) { Label = "Abstract" });
            lines.Add(new(Kind.AbstractHeader, group));
            foreach (var a in abstracts)
                lines.Add(new(Kind.AbstractRow, group)
                {
                    Label = $"{a.Name} ({Members(a.Members)})", Opening = a.Opening, Increase = a.Increase, Decrease = a.Decrease, Closing = a.Closing
                });
            lines.Add(new(Kind.GrandTotal, group)
            {
                Label = $"Grand total ({Members(rows.Select(r => r.Mem_Id).Distinct().Count())})",
                Opening = o, Increase = up, Decrease = down, Closing = c
            });
        }
        var balances = Math.Abs(o + up - down - c) < 0.005 ? "=" : "≠";
        lines.Add(new(Kind.Check, group)
        {
            Label = $"Check: Opening {Amount(o)} + {heading.Labels.Increase} {Amount(up)} − {heading.Labels.Decrease} {Amount(down)} {balances} Closing {Amount(c)}"
        });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static string Members(int count) => count == 1 ? "1 member" : count.ToString("N0", Indian) + " members";

    // Member numbers mix widths ("003129", "04496"); order them by value, keeping the printed text.
    private static (bool Numeric, ulong Value) MemberNumber(string? number) =>
        ulong.TryParse(number?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? (true, value) : (false, 0);

    private static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static NumberFormatInfo IndianNumbers()
    {
        var format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        format.NumberGroupSizes = [3, 2];
        return format;
    }

    private static string Amount(double value) => value.ToString("N2", Indian);

    // Detail lines leave zero blank; totals and balances always print.
    private static string Amount(double? value, bool always) =>
        value is not { } v || (v == 0 && !always) ? "" : Amount(v);

    // ---------------------------------------------------------------------------------------------
    // PDF
    // ---------------------------------------------------------------------------------------------

    private sealed class Fonts : IDisposable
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

    private static byte[] Pdf(Heading heading, List<Line> lines)
    {
        using var fonts = new Fonts();
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var muted = new SKPaint { Color = new SKColor(0x5F, 0x6B, 0x76), IsAntialias = true };
        using var headerFill = new SKPaint { Color = new SKColor(0xE9, 0xEE, 0xF3) };
        using var bandFill = new SKPaint { Color = new SKColor(0xF3, 0xF5, 0xF7) };
        using var grandFill = new SKPaint { Color = new SKColor(0xDC, 0xE3, 0xEA) };
        using var strong = new SKPaint { Color = new SKColor(0x5F, 0x6B, 0x76), StrokeWidth = .6f, Style = SKPaintStyle.Stroke };
        using var medium = new SKPaint { Color = new SKColor(0x9A, 0xA5, 0xB1), StrokeWidth = .6f, Style = SKPaintStyle.Stroke };
        using var light = new SKPaint { Color = new SKColor(0xD5, 0xDA, 0xE0), StrokeWidth = .4f, Style = SKPaintStyle.Stroke };
        using var dark = new SKPaint { Color = new SKColor(0x33, 0x3D, 0x47), StrokeWidth = 1, Style = SKPaintStyle.Stroke };

        var x = new float[Widths.Length + 1];
        x[0] = Left;
        for (var i = 0; i < Widths.Length; i++) x[i + 1] = x[i] + Widths[i];
        var societyLines = ReportFiles.Wrap(heading.Society, TableWidth, fonts.Society);
        var nameWidth = Widths[3] - 6;

        float HeightOf(Line line) => line.Kind switch
        {
            Kind.Member => RowHeight + (ReportFiles.Wrap(line.Name ?? "", nameWidth, fonts.Body).Count - 1) * Leading,
            Kind.Movement or Kind.MemberTotal => RowHeight,
            Kind.Ledger or Kind.LedgerTotal or Kind.GrandTotal or Kind.AbstractHeading or Kind.Check => 16,
            Kind.AbstractHeader => 22,
            Kind.AbstractRow => 14,
            Kind.Spacer => 10,
            Kind.Signatures => 58,
            Kind.Empty => 28,
            _ => RowHeight
        };

        // Header: society, address, title, period, rule, then the column heading row. Same on every page,
        // except that a page holding only the closing block (abstract, check, signatures) has no column row.
        float DrawHeading(SKCanvas? canvas, bool columns = true)
        {
            float baseline = Top + 11;
            foreach (var line in societyLines)
            {
                canvas?.DrawText(line, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Society, ink);
                baseline += 15;
            }
            baseline -= 15;
            if (heading.Address != null)
            {
                baseline += 13;
                canvas?.DrawText(heading.Address, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, muted);
            }
            baseline += 16;
            canvas?.DrawText(heading.Title.ToUpperInvariant(), PageWidth / 2, baseline, SKTextAlign.Center, fonts.Title, ink);
            baseline += 13;
            canvas?.DrawText(heading.Period, PageWidth / 2, baseline, SKTextAlign.Center, fonts.Small, ink);
            canvas?.DrawText("Amounts in Rupees", Left + TableWidth, baseline, SKTextAlign.Right, fonts.SmallItalic, muted);
            var rule = baseline + 6;
            canvas?.DrawLine(Left, rule, Left + TableWidth, rule, dark);
            var top = rule + 6;
            if (!columns) return top;
            if (canvas != null)
            {
                string[] labels = ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Opening\nBalance", "Date",
                    heading.Labels.Increase, heading.Labels.Decrease, "Closing\nBalance"];
                HeaderCells(canvas, top, HeaderRowHeight, labels.Select((l, i) => (i, 1, l)).ToArray());
            }
            return top + HeaderRowHeight;
        }

        void HeaderCells(SKCanvas canvas, float top, float height, (int Column, int Span, string Label)[] cells)
        {
            canvas.DrawRect(SKRect.Create(Left, top, TableWidth, height), headerFill);
            foreach (var (column, span, label) in cells)
            {
                var left = x[column];
                var width = x[column + span] - left;
                canvas.DrawRect(SKRect.Create(left, top, width, height), medium);
                var parts = label.Split('\n');
                var align = column is 0 or 5 ? SKTextAlign.Center : column >= 4 ? SKTextAlign.Right : SKTextAlign.Left;
                var baseline = top + height / 2 - (parts.Length - 1) * Leading / 2 + 3;
                foreach (var part in parts)
                {
                    Text(canvas, part, left, width, baseline, align, fonts.Bold, ink);
                    baseline += Leading;
                }
            }
        }

        var bodyTop = DrawHeading(null);
        var pages = Paginate(lines, HeightOf, bodyTop);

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
                    var next = i + 1 < page.Count ? page[i + 1] : null;
                    DrawLine(canvas, line, next, y, h);
                    y += h;
                }
                canvas.DrawLine(Left, FooterRule, Left + TableWidth, FooterRule, medium);
                canvas.DrawText($"Generated on {generated} · Branch {heading.Branch}", Left, FooterRule + 11, SKTextAlign.Left, fonts.Footer, muted);
                canvas.DrawText(heading.Title, PageWidth / 2, FooterRule + 11, SKTextAlign.Center, fonts.Footer, muted);
                canvas.DrawText($"Page {p + 1} of {pages.Count}", Left + TableWidth, FooterRule + 11, SKTextAlign.Right, fonts.Footer, muted);
                document.EndPage();
            }
            document.Close();
        }
        return stream.ToArray();

        void Verticals(SKCanvas canvas, float y, float h, IEnumerable<int> inner)
        {
            canvas.DrawLine(x[0], y, x[0], y + h, medium);
            canvas.DrawLine(x[^1], y, x[^1], y + h, medium);
            foreach (var i in inner) canvas.DrawLine(x[i], y, x[i], y + h, light);
        }

        void Amounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always)
        {
            Text(canvas, Amount(line.Opening, always), x[4], Widths[4], baseline, SKTextAlign.Right, font, ink);
            Text(canvas, Amount(line.Increase, always), x[6], Widths[6], baseline, SKTextAlign.Right, font, ink);
            Text(canvas, Amount(line.Decrease, always), x[7], Widths[7], baseline, SKTextAlign.Right, font, ink);
            Text(canvas, Amount(line.Closing, true), x[8], Widths[8], baseline, SKTextAlign.Right, font, ink);
        }

        void DrawLine(SKCanvas canvas, Line line, Line? next, float y, float h)
        {
            var baseline = y + 9.2f;
            switch (line.Kind)
            {
                case Kind.Ledger:
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), bandFill);
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), medium);
                    fonts.Bold.Size = 8.5f;
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + h / 2 + 3, SKTextAlign.Left, fonts.Bold, ink, 5);
                    fonts.Bold.Size = 8;
                    return;
                case Kind.Member:
                case Kind.Movement:
                    Verticals(canvas, y, h, Enumerable.Range(1, 8));
                    if (line.Kind == Kind.Member)
                    {
                        Text(canvas, line.Serial?.ToString(CultureInfo.InvariantCulture) ?? "", x[0], Widths[0], baseline, SKTextAlign.Center, fonts.Body, ink);
                        Text(canvas, line.MemberNo ?? "", x[1], Widths[1], baseline, SKTextAlign.Left, fonts.Body, ink);
                        Text(canvas, line.PerNo ?? "", x[2], Widths[2], baseline, SKTextAlign.Left, fonts.Body, ink);
                        var nameLine = baseline;
                        foreach (var part in ReportFiles.Wrap(line.Name ?? "", nameWidth, fonts.Body))
                        {
                            Text(canvas, part, x[3], Widths[3], nameLine, SKTextAlign.Left, fonts.Body, ink);
                            nameLine += Leading;
                        }
                    }
                    if (line.Date is { } date)
                        Text(canvas, date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), x[5], Widths[5], baseline, SKTextAlign.Center, fonts.Body, ink);
                    Amounts(canvas, line, baseline, fonts.Body, false);
                    break;
                case Kind.MemberTotal:
                    Verticals(canvas, y, h, Enumerable.Range(1, 8));
                    canvas.DrawLine(x[4], y, x[^1], y, medium);
                    Text(canvas, line.Label ?? "", x[3], Widths[3], baseline, SKTextAlign.Right, fonts.Italic, muted);
                    Amounts(canvas, line, baseline, fonts.Bold, true);
                    break;
                case Kind.LedgerTotal:
                case Kind.GrandTotal:
                    canvas.DrawRect(SKRect.Create(Left, y, TableWidth, h), line.Kind == Kind.GrandTotal ? grandFill : headerFill);
                    Verticals(canvas, y, h, [4, 5, 6, 7, 8]);
                    canvas.DrawLine(Left, y, Left + TableWidth, y, strong);
                    canvas.DrawLine(Left, y + 1.8f, Left + TableWidth, y + 1.8f, strong);
                    canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, strong);
                    Text(canvas, line.Label ?? "", x[0], x[4] - x[0], y + h / 2 + 3.5f, SKTextAlign.Left, fonts.Bold, ink, 5);
                    Amounts(canvas, line, y + h / 2 + 3.5f, fonts.Bold, true);
                    return;
                case Kind.AbstractHeading:
                    fonts.Bold.Size = 9;
                    canvas.DrawText((line.Label ?? "").ToUpperInvariant(), Left, y + 12, SKTextAlign.Left, fonts.Bold, ink);
                    fonts.Bold.Size = 8;
                    return;
                case Kind.AbstractHeader:
                    HeaderCells(canvas, y, h, [(0, 4, "Ledger"), (4, 1, "Opening\nBalance"), (5, 1, ""),
                        (6, 1, heading.Labels.Increase), (7, 1, heading.Labels.Decrease), (8, 1, "Closing\nBalance")]);
                    return;
                case Kind.AbstractRow:
                    Verticals(canvas, y, h, [4, 5, 6, 7, 8]);
                    canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, light);
                    Text(canvas, line.Label ?? "", x[0], x[4] - x[0], y + h / 2 + 3, SKTextAlign.Left, fonts.Body, ink, 5);
                    Amounts(canvas, line, y + h / 2 + 3, fonts.Body, true);
                    return;
                case Kind.Check:
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + 11, SKTextAlign.Left, fonts.SmallItalic, muted, 0);
                    return;
                case Kind.Signatures:
                    float[] centres = [Left + 75, PageWidth / 2, Left + TableWidth - 75];
                    for (var s = 0; s < 3; s++)
                    {
                        if (string.IsNullOrEmpty(heading.Signatures[s])) continue;
                        canvas.DrawLine(centres[s] - 65, y + h - 18, centres[s] + 65, y + h - 18, strong);
                        canvas.DrawText(heading.Signatures[s], centres[s], y + h - 7, SKTextAlign.Center, fonts.Bold, ink);
                    }
                    return;
                case Kind.Empty:
                    Text(canvas, line.Label ?? "", Left, TableWidth, y + 16, SKTextAlign.Center, fonts.Italic, muted);
                    return;
                default:
                    return;
            }
            // Close each member block, and the table at the foot of a page.
            if (next == null || next.Kind is not (Kind.Movement or Kind.MemberTotal))
                canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, next == null ? medium : light);
        }
    }

    private static void Text(SKCanvas canvas, string text, float left, float width, float baseline, SKTextAlign align,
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

    private static List<List<Line>> Paginate(List<Line> lines, Func<Line, float> heightOf, float bodyTop)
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
            if (pages[^1].Count > 0 && y + height > BodyBottom) NewPage(lines[start]);
            for (var i = start; i < end; i++)
            {
                var line = lines[i];
                // Only a block taller than a page reaches this split.
                if (pages[^1].Count > 0 && y + heightOf(line) > BodyBottom) NewPage(line);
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

    // Order matches the cellXfs written by WorkbookStyles.
    private enum X { Default, Society, Address, Title, Period, Note, HeadText, HeadAmount, Band, Text, Center, Date, Amount,
        SubLabel, SubAmount, TotalLabel, TotalAmount, GrandLabel, GrandAmount, Check, Signature, Heading, Serial }

    private static byte[] Workbook(Heading heading, List<Line> lines)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var data = new XElement(ns + "sheetData");
        var merges = new List<string>();
        int rowNumber = 0;
        const int last = 8;

        XElement Row(double? height = null)
        {
            var row = new XElement(ns + "row", new XAttribute("r", ++rowNumber));
            if (height is { } h) row.Add(new XAttribute("ht", h), new XAttribute("customHeight", 1));
            data.Add(row);
            return row;
        }
        string Ref(int column, int row) => $"{(char)('A' + column)}{row}";
        void Put(XElement row, int column, object? value, X style, int span = 1)
        {
            var r = (int)row.Attribute("r")!;
            if (span > 1) merges.Add($"{Ref(column, r)}:{Ref(column + span - 1, r)}");
            var cell = new XElement(ns + "c", new XAttribute("r", Ref(column, r)), new XAttribute("s", (int)style));
            switch (value)
            {
                case null: break;
                case double or int: cell.Add(new XElement(ns + "v", Convert.ToString(value, CultureInfo.InvariantCulture))); break;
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
        object? Value(double? amount, bool always) => amount is { } v && (always || v != 0) ? v : null;
        void AmountCells(XElement row, Line line, X style, X blank, bool always)
        {
            Put(row, 4, Value(line.Opening, always), style);
            Put(row, 5, null, blank);
            Put(row, 6, Value(line.Increase, always), style);
            Put(row, 7, Value(line.Decrease, always), style);
            Put(row, 8, Value(line.Closing, true), style);
        }

        Put(Row(20), 0, heading.Society, X.Society, last + 1);
        Put(Row(14), 0, heading.Address, X.Address, last + 1);
        Put(Row(18), 0, heading.Title.ToUpperInvariant(), X.Title, last + 1);
        Put(Row(14), 0, heading.Period, X.Period, last + 1);
        var note = Row(14);
        Put(note, 6, "Amounts in Rupees", X.Note, 3);
        var columns = Row(30);
        string[] labels = ["Sl No", "Member No", "Per No", "Member Name", "Opening Balance", "Date",
            heading.Labels.Increase, heading.Labels.Decrease, "Closing Balance"];
        for (var i = 0; i < labels.Length; i++) Put(columns, i, labels[i], i is 4 or 6 or 7 or 8 ? X.HeadAmount : X.HeadText);

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case Kind.Ledger:
                    Put(Row(18), 0, line.Label, X.Band, last + 1);
                    break;
                case Kind.Member:
                {
                    var row = Row();
                    Put(row, 0, line.Serial, X.Serial);
                    Put(row, 1, line.MemberNo, X.Text);
                    Put(row, 2, line.PerNo, X.Text);
                    Put(row, 3, line.Name, X.Text);
                    Put(row, 4, Value(line.Opening, false), X.Amount);
                    Put(row, 5, line.Date, line.Date == null ? X.Center : X.Date);
                    Put(row, 6, Value(line.Increase, false), X.Amount);
                    Put(row, 7, Value(line.Decrease, false), X.Amount);
                    Put(row, 8, Value(line.Closing, true), X.Amount);
                    break;
                }
                case Kind.Movement:
                {
                    var row = Row();
                    for (var i = 0; i < 4; i++) Put(row, i, null, X.Text);
                    Put(row, 4, null, X.Amount);
                    Put(row, 5, line.Date, X.Date);
                    Put(row, 6, Value(line.Increase, false), X.Amount);
                    Put(row, 7, Value(line.Decrease, false), X.Amount);
                    Put(row, 8, Value(line.Closing, true), X.Amount);
                    break;
                }
                case Kind.MemberTotal:
                {
                    var row = Row();
                    for (var i = 0; i < 3; i++) Put(row, i, null, X.Text);
                    Put(row, 3, line.Label, X.SubLabel);
                    AmountCells(row, line, X.SubAmount, X.Center, true);
                    break;
                }
                case Kind.LedgerTotal:
                case Kind.GrandTotal:
                {
                    var grand = line.Kind == Kind.GrandTotal;
                    var row = Row(18);
                    Put(row, 0, line.Label, grand ? X.GrandLabel : X.TotalLabel, 4);
                    AmountCells(row, line, grand ? X.GrandAmount : X.TotalAmount, grand ? X.GrandLabel : X.TotalLabel, true);
                    break;
                }
                case Kind.Spacer:
                    Row();
                    break;
                case Kind.AbstractHeading:
                    Put(Row(18), 0, (line.Label ?? "").ToUpperInvariant(), X.Heading, 4);
                    break;
                case Kind.AbstractHeader:
                {
                    var row = Row(30);
                    Put(row, 0, "Ledger", X.HeadText, 4);
                    Put(row, 4, "Opening Balance", X.HeadAmount);
                    Put(row, 5, null, X.HeadText);
                    Put(row, 6, heading.Labels.Increase, X.HeadAmount);
                    Put(row, 7, heading.Labels.Decrease, X.HeadAmount);
                    Put(row, 8, "Closing Balance", X.HeadAmount);
                    break;
                }
                case Kind.AbstractRow:
                {
                    var row = Row();
                    Put(row, 0, line.Label, X.Text, 4);
                    AmountCells(row, line, X.Amount, X.Center, true);
                    break;
                }
                case Kind.Check:
                    Put(Row(18), 0, line.Label, X.Check, last + 1);
                    break;
                case Kind.Signatures:
                {
                    Row(36);
                    var row = Row(16);
                    Put(row, 0, heading.Signatures[0], string.IsNullOrEmpty(heading.Signatures[0]) ? X.Default : X.Signature, 3);
                    Put(row, 4, heading.Signatures[1], string.IsNullOrEmpty(heading.Signatures[1]) ? X.Default : X.Signature, 2);
                    Put(row, 7, heading.Signatures[2], string.IsNullOrEmpty(heading.Signatures[2]) ? X.Default : X.Signature, 2);
                    break;
                }
                case Kind.Empty:
                    Put(Row(24), 0, line.Label, X.Check, last + 1);
                    break;
            }
        }

        double[] widths = [6, 11, 10, 34, 16, 12, 15, 15, 16];
        var sheet = new XElement(ns + "worksheet",
            new XElement(ns + "sheetPr", new XElement(ns + "pageSetUpPr", new XAttribute("fitToPage", 1))),
            new XElement(ns + "sheetViews", new XElement(ns + "sheetView", new XAttribute("showGridLines", 0), new XAttribute("workbookViewId", 0),
                new XElement(ns + "pane", new XAttribute("ySplit", 6), new XAttribute("topLeftCell", "A7"),
                    new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")),
                new XElement(ns + "selection", new XAttribute("pane", "bottomLeft"), new XAttribute("activeCell", "A7"), new XAttribute("sqref", "A7")))),
            new XElement(ns + "sheetFormatPr", new XAttribute("defaultRowHeight", 15)),
            new XElement(ns + "cols", widths.Select((w, i) => new XElement(ns + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1),
                new XAttribute("width", w), new XAttribute("customWidth", 1)))),
            data);
        if (merges.Count > 0)
            sheet.Add(new XElement(ns + "mergeCells", new XAttribute("count", merges.Count),
                merges.Select(m => new XElement(ns + "mergeCell", new XAttribute("ref", m)))));
        sheet.Add(
            new XElement(ns + "printOptions", new XAttribute("horizontalCentered", 1)),
            new XElement(ns + "pageMargins", new XAttribute("left", .4), new XAttribute("right", .4), new XAttribute("top", .5),
                new XAttribute("bottom", .6), new XAttribute("header", .2), new XAttribute("footer", .3)),
            new XElement(ns + "pageSetup", new XAttribute("paperSize", 9), new XAttribute("orientation", "portrait"),
                new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)),
            new XElement(ns + "headerFooter", new XElement(ns + "oddFooter",
                $"&L&8Generated &D &T&C&8{heading.Title.Replace("&", "&&")}&R&8Page &P of &N")));
        return SingleSheetWorkbook.CreateStyled(heading.Labels.Sheet, sheet.ToString(SaveOptions.DisableFormatting),
            WorkbookStyles(ns), "$1:$6");
    }

    private static string WorkbookStyles(XNamespace ns)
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
            [X.Serial] = Xf(1, 0, 0, 1, "center")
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
