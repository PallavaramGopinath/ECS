using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Members cancelled between two dates (report 9), on A4 portrait. A block per member and voucher: a line per ledger
/// of the member's own lines (payments of share capital, deposits and interest; recoveries such as loans), then the
/// net amount and how it reached the member. The settling lines (<see cref="rptMemberCancellation.Settlement"/>: cash,
/// bank, or a credit to the member suspense creditor) are not listed as particulars, so a net parked in the suspense
/// creditor shows as the amount it is, not as nil. A grand total, a check that the settling lines account for the net,
/// and signatures close the report. Page, heading, totals and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class MemberCancellationExport
{
    private const int VoucherColumn = 4, ParticularsColumn = 5, PaymentColumn = 6, RecoveryColumn = 7, NetColumn = 8;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed record Settled(double Suspense, double Bank, double Cash);

    public static byte[] Write(string format, string society, string? address, string branch, DateTime from, DateTime to,
        IReadOnlyList<rptMemberCancellation> rows, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var heading = Heading.Create(society, address, "Members Cancellation", $"For the period {from:dd-MM-yyyy} to {to:dd-MM-yyyy}",
            branch, firstSignature, secondSignature, thirdSignature);
        // Sl No, Member No, Per No, Member Name, Date / Voucher No, Particulars, Payments, Recoveries, Net.
        var layout = new Layout("Members Cancellation", [22, 40, 38, 96, 48, 127, 56, 54, 58], [6, 11, 10, 28, 13, 34, 15, 15, 15],
            ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Date /\nVoucher No", "Particulars", "Payments", "Recoveries", "Net\nAmount"],
            [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Center, SKTextAlign.Left,
                SKTextAlign.Right, SKTextAlign.Right, SKTextAlign.Right],
            FirstAmount: PaymentColumn,
            AbstractHeader: [(0, PaymentColumn, "Particulars"), (PaymentColumn, 1, "Payments"), (RecoveryColumn, 1, "Recoveries"),
                (NetColumn, 1, "Net\nAmount")],
            NoteCell: (6, 3), SignatureCells: [(0, 3), (4, 2), (7, 2)]);
        var lines = BuildLines(from, to, rows, heading);
        return format switch
        {
            "pdf" => Pdf(heading, layout, lines),
            "xlsx" => Workbook(heading, layout, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    // Money that reached the member through the settling lines: receipts on them, less any payments.
    private static double Reached(IEnumerable<rptMemberCancellation> lines) => Round(lines.Sum(l => l.Voc_Rpt - l.Voc_Pmt));

    private static string SettledText(double net, IReadOnlyList<rptMemberCancellation> settling)
    {
        if (settling.Count == 0)
            return Math.Abs(net) < 0.005 ? "Net — nil, adjusted against recoveries" : "Net";
        List<(string Text, double Amount)> parts = [];
        var suspense = settling.Where(l => l.Settlement == "Suspense").ToList();
        if (suspense.Count > 0)
        {
            var ledger = suspense.Select(l => l.Led_Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n));
            parts.Add(($"credited to member suspense creditor{(ledger == null ? "" : $" ({ledger})")}", Reached(suspense)));
        }
        var bank = settling.Where(l => l.Settlement == "Bank").ToList();
        if (bank.Count > 0)
        {
            var cheque = bank.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Fvb_Cheque_No));
            var text = cheque == null
                ? $"paid through {bank.Select(l => l.Led_Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "bank"}"
                : $"paid by cheque {cheque.Fvb_Cheque_No!.Trim()}" +
                  (cheque.Fvb_Cheque_Date is { } date ? $" dt {date.ToString("dd-MM-yyyy", Invariant)}" : "");
            parts.Add((text, Reached(bank)));
        }
        var cash = settling.Where(l => l.Settlement == "Cash").ToList();
        if (cash.Count > 0) parts.Add(("paid in cash", Reached(cash)));
        return "Net — " + (parts.Count == 1 ? parts[0].Text : string.Join(" + ", parts.Select(p => $"{p.Text} {Amount(p.Amount)}")));
    }

    private static List<Line> BuildLines(DateTime from, DateTime to, IReadOnlyList<rptMemberCancellation> rows, Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No member cancellations from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}." });
            return lines;
        }

        var members = ByMemberNo(rows.GroupBy(r => r.Mem_Id), m => m.First().MemberNo, m => m.Key).ToList();
        int group = 0, serial = 0, vouchers = 0;
        double payments = 0, recoveries = 0, net = 0;
        Settled settled = new(0, 0, 0);
        foreach (var member in members)
        {
            group++;
            var first = member.First();
            var head = new Line(Kind.Member, group)
            {
                Serial = ++serial, MemberNo = first.MemberNo?.Trim(), PerNo = first.PerNo?.Trim(), Name = first.MemberName?.Trim()
            };
            var memberFirst = true;
            foreach (var voucher in member.GroupBy(r => r.Voc_Id).OrderBy(v => v.First().Voc_Date).ThenBy(v => v.Key))
            {
                vouchers++;
                var particulars = voucher.Where(l => l.Settlement == null)
                    .GroupBy(l => (l.Led_Id, Name: l.Led_Name?.Trim() ?? ""))
                    .Select(g => (g.Key.Name, Payment: Round(g.Sum(l => l.Voc_Pmt)), Recovery: Round(g.Sum(l => l.Voc_Rpt))))
                    .Where(p => p.Payment != 0 || p.Recovery != 0)
                    .OrderBy(p => p.Payment > 0 ? 0 : 1).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (particulars.Count == 0) particulars.Add(("", 0, 0));
                var settling = voucher.Where(l => l.Settlement != null).ToList();

                var voucherLines = new List<Line>();
                for (var i = 0; i < particulars.Count; i++)
                {
                    var line = i == 0 && memberFirst ? head : new Line(Kind.Movement, group);
                    voucherLines.Add(line with
                    {
                        Date = i == 0 ? voucher.First().Voc_Date : null,
                        Texts = Texts(particulars[i].Name),
                        Increase = particulars[i].Payment, Decrease = particulars[i].Recovery
                    });
                }
                memberFirst = false;

                double paid = Round(particulars.Sum(p => p.Payment)), recovered = Round(particulars.Sum(p => p.Recovery));
                var balance = Round(paid - recovered);
                voucherLines.Add(new Line(Kind.MemberTotal, group)
                {
                    Label = SettledText(balance, settling), Increase = paid, Decrease = recovered, Closing = balance
                });
                // The voucher number sits under its date, on the voucher's second line.
                voucherLines[1] = voucherLines[1] with { Texts = Texts(voucherLines[1].Texts?[ParticularsColumn], voucher.First().Voc_No?.Trim()) };
                lines.AddRange(voucherLines);

                payments += paid; recoveries += recovered; net += balance;
                settled = new(settled.Suspense + Reached(settling.Where(l => l.Settlement == "Suspense")),
                    settled.Bank + Reached(settling.Where(l => l.Settlement == "Bank")),
                    settled.Cash + Reached(settling.Where(l => l.Settlement == "Cash")));
            }
        }

        group++;
        lines.Add(new(Kind.Spacer, group));
        lines.Add(new(Kind.GrandTotal, group)
        {
            Label = $"Grand total ({Members(serial)}, {vouchers.ToString("N0", Indian)} voucher{(vouchers == 1 ? "" : "s")})",
            Increase = Round(payments), Decrease = Round(recoveries), Closing = Round(net)
        });
        double reached = Round(settled.Suspense + settled.Bank + settled.Cash);
        var balances = Math.Abs(Round(net) - reached) < 0.005 ? "=" : "≠";
        lines.Add(new(Kind.Note, group)
        {
            Label = $"Check: Payments {Amount(Round(payments))} − Recoveries {Amount(Round(recoveries))} = Net {Amount(Round(net))} {balances} " +
                    $"member suspense creditor {Amount(Round(settled.Suspense))} + cheque / bank {Amount(Round(settled.Bank))} + " +
                    $"cash {Amount(Round(settled.Cash))}"
        });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static string?[] Texts(string? particulars, string? voucherNo = null) =>
        [null, null, null, null, voucherNo, particulars, null, null, null];

    // A net line spans the name, date and particulars columns unless it carries the voucher number (a one-line voucher).
    private static bool SpansLabel(Line line) => line.Texts?[VoucherColumn] is not { Length: > 0 };

    private static byte[] Pdf(Heading heading, Layout layout, List<Line> lines)
    {
        using var pdf = new MemberRegister.Pdf(heading, layout);
        var fonts = pdf.Fonts;
        var ink = pdf.Ink;

        void Amounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always)
        {
            pdf.Cell(canvas, Amount(line.Increase, always), PaymentColumn, baseline, SKTextAlign.Right, font);
            pdf.Cell(canvas, Amount(line.Decrease, always), RecoveryColumn, baseline, SKTextAlign.Right, font);
            pdf.Cell(canvas, Amount(line.Closing, always), NetColumn, baseline, SKTextAlign.Right, font);
        }

        void VoucherNo(SKCanvas canvas, Line line, float baseline)
        {
            if (line.Texts?[VoucherColumn] is { Length: > 0 } number)
                pdf.Cell(canvas, number, VoucherColumn, baseline, SKTextAlign.Center, fonts.Footer, ink.Muted);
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
                        pdf.Cell(canvas, date.ToString("dd-MM-yyyy", Invariant), VoucherColumn, baseline, SKTextAlign.Center, fonts.Body);
                    VoucherNo(canvas, line, baseline);
                    pdf.WrappedCell(canvas, line.Texts?[ParticularsColumn], ParticularsColumn, baseline);
                    Amounts(canvas, line, baseline, fonts.Body, false);
                    break;
                case Kind.MemberTotal when SpansLabel(line):
                    // One line, right-aligned to the amounts, across the name, date and particulars columns.
                    pdf.Verticals(canvas, y, h, [1, 2, 3, PaymentColumn, RecoveryColumn, NetColumn]);
                    canvas.DrawLine(pdf.X[NameColumn], y, pdf.Right, y, ink.Medium);
                    Text(canvas, line.Label ?? "", pdf.X[NameColumn], pdf.X[PaymentColumn] - pdf.X[NameColumn], baseline, SKTextAlign.Right,
                        fonts.Italic, ink.Muted);
                    Amounts(canvas, line, baseline, fonts.Bold, true);
                    break;
                case Kind.MemberTotal:
                    // The voucher number of a one-line voucher sits here, so the label keeps to the particulars and wraps.
                    pdf.Verticals(canvas, y, h, Enumerable.Range(1, 8));
                    canvas.DrawLine(pdf.X[ParticularsColumn], y, pdf.Right, y, ink.Medium);
                    VoucherNo(canvas, line, baseline);
                    foreach (var part in pdf.Wrap(line.Label, ParticularsColumn))
                    {
                        pdf.Cell(canvas, part, ParticularsColumn, baseline, SKTextAlign.Left, fonts.Italic, ink.Muted);
                        baseline += Leading;
                    }
                    Amounts(canvas, line, y + 9.2f, fonts.Bold, true);
                    break;
                default:
                    return;
            }
            // Close each member block, and the table at the foot of a page.
            if (next == null || next.Kind is not (Kind.Movement or Kind.MemberTotal))
                canvas.DrawLine(Left, y + h, pdf.Right, y + h, next == null ? ink.Medium : ink.Light);
        }

        float? Height(Line line) => line.Kind switch
        {
            Kind.Member => pdf.WrappedHeight(line, NameColumn, ParticularsColumn),
            Kind.Movement => pdf.WrappedHeight(line, ParticularsColumn),
            Kind.MemberTotal when SpansLabel(line) => RowHeight,
            Kind.MemberTotal => RowHeight + (pdf.Wrap(line.Label, ParticularsColumn).Count - 1) * Leading,
            _ => null
        };

        return pdf.Write(lines, Amounts, Detail, Height);
    }

    private static byte[] Workbook(Heading heading, Layout layout, List<Line> lines)
    {
        var sheet = new Sheet(heading, layout);

        static void AmountCells(Sheet sheet, XElement row, Line line, X style, X blank, bool always)
        {
            sheet.Put(row, PaymentColumn, Sheet.Value(line.Increase, always), style);
            sheet.Put(row, RecoveryColumn, Sheet.Value(line.Decrease, always), style);
            sheet.Put(row, NetColumn, Sheet.Value(line.Closing, always), style);
        }

        foreach (var line in lines)
        {
            if (sheet.PutShared(line, AmountCells)) continue;
            var row = sheet.Row();
            switch (line.Kind)
            {
                case Kind.Member:
                case Kind.Movement:
                    if (line.Kind == Kind.Member) sheet.MemberCells(row, line);
                    else for (var i = 0; i < VoucherColumn; i++) sheet.Put(row, i, null, X.Text);
                    if (line.Date != null) sheet.Put(row, VoucherColumn, line.Date, X.Date);
                    else sheet.Put(row, VoucherColumn, line.Texts?[VoucherColumn], X.Center);
                    sheet.Put(row, ParticularsColumn, line.Texts?[ParticularsColumn], X.Text);
                    AmountCells(sheet, row, line, X.Amount, X.Center, false);
                    break;
                case Kind.MemberTotal:
                    for (var i = 0; i < NameColumn; i++) sheet.Put(row, i, null, X.Text);
                    if (SpansLabel(line)) sheet.Put(row, NameColumn, line.Label, X.SubLabel, PaymentColumn - NameColumn);
                    else
                    {
                        sheet.Put(row, NameColumn, null, X.Text);
                        sheet.Put(row, VoucherColumn, line.Texts?[VoucherColumn], X.Center);
                        sheet.Put(row, ParticularsColumn, line.Label, X.Text);
                    }
                    AmountCells(sheet, row, line, X.SubAmount, X.Center, true);
                    break;
            }
        }
        return sheet.Build();
    }
}
