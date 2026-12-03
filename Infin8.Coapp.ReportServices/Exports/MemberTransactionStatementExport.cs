using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Date-wise member statement for share capital (Trn_Type 3), suspense creditors (2) and suspense debtors (1).
/// A member with no movement takes one line. Each movement date adds a line, and a member total follows only
/// when there are several dates. One line model feeds both formats, so the PDF and the workbook always carry
/// the same lines and totals. Page, heading, totals and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class MemberTransactionStatementExport
{
    // Increase is the column that raises the balance: receipts for share capital and creditors,
    // payments for debtors. It is printed first, as in MemberTransaction.rdlc.
    private sealed record Labels(string Title, string Sheet, string Increase, string Decrease);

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
        var heading = Heading.Create(society, address, labels.Title, $"For the period {from:dd-MM-yyyy} to {to:dd-MM-yyyy}", branch,
            firstSignature, secondSignature, thirdSignature);
        // Sl No, Member No, Per No, Member Name, Opening, Date, increase, decrease, Closing.
        var layout = new Layout(labels.Sheet, [24, 44, 42, 129, 66, 50, 60, 60, 64], [6, 11, 10, 34, 16, 12, 15, 15, 16],
            ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Opening\nBalance", "Date", labels.Increase, labels.Decrease, "Closing\nBalance"],
            [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Right, SKTextAlign.Center,
                SKTextAlign.Right, SKTextAlign.Right, SKTextAlign.Right],
            FirstAmount: 4,
            AbstractHeader: [(0, 4, "Ledger"), (4, 1, "Opening\nBalance"), (5, 1, ""), (6, 1, labels.Increase), (7, 1, labels.Decrease),
                (8, 1, "Closing\nBalance")],
            NoteCell: (6, 3), SignatureCells: [(0, 3), (4, 2), (7, 2)]);
        var lines = BuildLines(trnType, from, to, rows, labels, heading);
        return format switch
        {
            "pdf" => Pdf(heading, layout, lines),
            "xlsx" => Workbook(heading, layout, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    private static List<Line> BuildLines(int trnType, DateTime from, DateTime to, IReadOnlyList<rptMemberTrn> rows, Labels labels,
        Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No balances or transactions for {from:dd-MM-yyyy} to {to:dd-MM-yyyy}." });
            return lines;
        }

        double Up(rptMemberTrn r) => trnType == 1 ? r.Pmt_Amt : r.Rpt_Amt;
        double Down(rptMemberTrn r) => trnType == 1 ? r.Rpt_Amt : r.Pmt_Amt;
        var ledgers = Ledgers(rows).ToList();
        int group = 0;
        List<(string Name, int Members, double Opening, double Increase, double Decrease, double Closing)> abstracts = [];

        foreach (var ledger in ledgers)
        {
            lines.Add(new(Kind.Ledger, group + 1) { Label = ledger.Name });
            int serial = 0;
            double opening = 0, increase = 0, decrease = 0, closing = 0;
            foreach (var member in Members(ledger.Rows))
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
        lines.Add(new(Kind.Note, group)
        {
            Label = $"Check: Opening {Amount(o)} + {labels.Increase} {Amount(up)} − {labels.Decrease} {Amount(down)} {balances} Closing {Amount(c)}"
        });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static byte[] Pdf(Heading heading, Layout layout, List<Line> lines)
    {
        using var pdf = new MemberRegister.Pdf(heading, layout);
        var fonts = pdf.Fonts;
        var ink = pdf.Ink;

        void Amounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always)
        {
            pdf.Cell(canvas, Amount(line.Opening, always), 4, baseline, SKTextAlign.Right, font);
            pdf.Cell(canvas, Amount(line.Increase, always), 6, baseline, SKTextAlign.Right, font);
            pdf.Cell(canvas, Amount(line.Decrease, always), 7, baseline, SKTextAlign.Right, font);
            pdf.Cell(canvas, Amount(line.Closing, true), 8, baseline, SKTextAlign.Right, font);
        }

        void Detail(SKCanvas canvas, Line line, Line? next, float y, float h)
        {
            var baseline = y + 9.2f;
            switch (line.Kind)
            {
                case Kind.Member:
                case Kind.Movement:
                    pdf.Verticals(canvas, y, h, Enumerable.Range(1, 8));
                    if (line.Kind == Kind.Member) pdf.MemberCells(canvas, line, baseline);
                    if (line.Date is { } date)
                        pdf.Cell(canvas, date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), 5, baseline, SKTextAlign.Center, fonts.Body);
                    Amounts(canvas, line, baseline, fonts.Body, false);
                    break;
                case Kind.MemberTotal:
                    pdf.Verticals(canvas, y, h, Enumerable.Range(1, 8));
                    canvas.DrawLine(pdf.X[4], y, pdf.X[^1], y, ink.Medium);
                    pdf.Cell(canvas, line.Label ?? "", NameColumn, baseline, SKTextAlign.Right, fonts.Italic, ink.Muted);
                    Amounts(canvas, line, baseline, fonts.Bold, true);
                    break;
                default:
                    return;
            }
            // Close each member block, and the table at the foot of a page.
            if (next == null || next.Kind is not (Kind.Movement or Kind.MemberTotal))
                canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, next == null ? ink.Medium : ink.Light);
        }

        return pdf.Write(lines, Amounts, Detail);
    }

    private static byte[] Workbook(Heading heading, Layout layout, List<Line> lines)
    {
        var sheet = new Sheet(heading, layout);

        static void AmountCells(Sheet sheet, XElement row, Line line, X style, X blank, bool always)
        {
            sheet.Put(row, 4, Sheet.Value(line.Opening, always), style);
            sheet.Put(row, 5, null, blank);
            sheet.Put(row, 6, Sheet.Value(line.Increase, always), style);
            sheet.Put(row, 7, Sheet.Value(line.Decrease, always), style);
            sheet.Put(row, 8, Sheet.Value(line.Closing, true), style);
        }

        foreach (var line in lines)
        {
            if (sheet.PutShared(line, AmountCells)) continue;
            var row = sheet.Row();
            switch (line.Kind)
            {
                case Kind.Member:
                    sheet.MemberCells(row, line);
                    sheet.Put(row, 4, Sheet.Value(line.Opening, false), X.Amount);
                    sheet.Put(row, 5, line.Date, line.Date == null ? X.Center : X.Date);
                    sheet.Put(row, 6, Sheet.Value(line.Increase, false), X.Amount);
                    sheet.Put(row, 7, Sheet.Value(line.Decrease, false), X.Amount);
                    sheet.Put(row, 8, Sheet.Value(line.Closing, true), X.Amount);
                    break;
                case Kind.Movement:
                    for (var i = 0; i < 4; i++) sheet.Put(row, i, null, X.Text);
                    sheet.Put(row, 4, null, X.Amount);
                    sheet.Put(row, 5, line.Date, X.Date);
                    sheet.Put(row, 6, Sheet.Value(line.Increase, false), X.Amount);
                    sheet.Put(row, 7, Sheet.Value(line.Decrease, false), X.Amount);
                    sheet.Put(row, 8, Sheet.Value(line.Closing, true), X.Amount);
                    break;
                case Kind.MemberTotal:
                    for (var i = 0; i < 3; i++) sheet.Put(row, i, null, X.Text);
                    sheet.Put(row, NameColumn, line.Label, X.SubLabel);
                    AmountCells(sheet, row, line, X.SubAmount, X.Center, true);
                    break;
            }
        }
        return sheet.Build();
    }
}
