using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Member-wise outstanding as on a date for share capital (Trn_Type 3), suspense creditors (2) and suspense
/// debtors (1): one line per member under each ledger, a total per ledger, an abstract when there are several
/// ledgers, and signatures. It lists what <c>GetRptMemberTrnOS</c> returns, which is only balances above zero.
/// Page, heading, totals and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class MemberOutstandingExport
{
    public static byte[] Write(string format, int trnType, string society, string? address, string branch, DateTime asOn,
        IReadOnlyList<rptMemberTrn> rows, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var (title, sheetName) = trnType switch
        {
            3 => ("Member Share Capital Outstanding — Member-wise", "Share Capital"),
            2 => ("Member Suspense Creditors Outstanding — Ledger-wise", "Suspense Creditors"),
            1 => ("Member Suspense Debtors Outstanding — Ledger-wise", "Suspense Debtors"),
            _ => throw new ArgumentOutOfRangeException(nameof(trnType), "Only Trn_Type 1, 2 and 3 have an outstanding statement.")
        };
        var heading = Heading.Create(society, address, title, $"As on {asOn:dd-MM-yyyy}", branch, firstSignature, secondSignature, thirdSignature);
        // Sl No, Member No, Per No, Member Name, Balance.
        var layout = new Layout(sheetName, [30, 64, 64, 271, 110], [7, 12, 12, 42, 18],
            ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Balance"],
            [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Right],
            FirstAmount: 4, AbstractHeader: [(0, 4, "Ledger"), (4, 1, "Balance")],
            NoteCell: (3, 2), SignatureCells: [(0, 3), (3, 1), (4, 1)], SignatureRules: false);
        var lines = BuildLines(asOn, rows, heading);
        return format switch
        {
            "pdf" => Pdf(heading, layout, lines),
            "xlsx" => Workbook(heading, layout, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    private static List<Line> BuildLines(DateTime asOn, IReadOnlyList<rptMemberTrn> rows, Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No member has a balance as on {asOn:dd-MM-yyyy}." });
            return lines;
        }

        var ledgers = Ledgers(rows).ToList();
        int group = 0;
        List<(string Name, int Members, double Balance)> abstracts = [];
        foreach (var ledger in ledgers)
        {
            lines.Add(new(Kind.Ledger, group + 1) { Label = ledger.Name });
            int serial = 0;
            double total = 0;
            foreach (var member in Members(ledger.Rows))
            {
                group++;
                var balance = Round(member.Rows.Sum(r => r.Amt_CB));
                lines.Add(new(Kind.Member, group)
                {
                    Serial = ++serial, MemberNo = member.First.MemberNo?.Trim(), PerNo = member.First.PerNo?.Trim(),
                    Name = member.First.MemberName?.Trim(), Closing = balance
                });
                total += balance;
            }
            abstracts.Add((ledger.Name, serial, Round(total)));
            var single = ledgers.Count == 1;
            lines.Add(new(single ? Kind.GrandTotal : Kind.LedgerTotal, group)
            {
                Label = $"{(single ? "Grand total" : "Total")} — {ledger.Name} ({Members(serial)})", Closing = Round(total)
            });
        }

        group++;
        lines.Add(new(Kind.Spacer, group));
        if (abstracts.Count > 1)
        {
            lines.Add(new(Kind.AbstractHeading, group) { Label = "Abstract" });
            lines.Add(new(Kind.AbstractHeader, group));
            foreach (var a in abstracts)
                lines.Add(new(Kind.AbstractRow, group) { Label = $"{a.Name} ({Members(a.Members)})", Closing = a.Balance });
            lines.Add(new(Kind.GrandTotal, group)
            {
                Label = $"Grand total ({Members(rows.Select(r => r.Mem_Id).Distinct().Count())})",
                Closing = Round(abstracts.Sum(a => a.Balance))
            });
        }
        lines.Add(new(Kind.Note, group)
        {
            Label = $"Lists members with a balance above zero as on {asOn:dd-MM-yyyy}. Nil and reverse balances are left out."
        });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static byte[] Pdf(Heading heading, Layout layout, List<Line> lines)
    {
        using var pdf = new MemberRegister.Pdf(heading, layout);

        void Amounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always) =>
            pdf.Cell(canvas, Amount(line.Closing, true), 4, baseline, SKTextAlign.Right, font);

        void Detail(SKCanvas canvas, Line line, Line? next, float y, float h)
        {
            if (line.Kind != Kind.Member) return;
            var baseline = y + 9.2f;
            pdf.Verticals(canvas, y, h, [1, 2, 3, 4]);
            pdf.MemberCells(canvas, line, baseline);
            Amounts(canvas, line, baseline, pdf.Fonts.Body, true);
            canvas.DrawLine(Left, y + h, Left + TableWidth, y + h, next == null ? pdf.Ink.Medium : pdf.Ink.Light);
        }

        return pdf.Write(lines, Amounts, Detail);
    }

    private static byte[] Workbook(Heading heading, Layout layout, List<Line> lines)
    {
        var sheet = new Sheet(heading, layout);

        static void AmountCells(Sheet sheet, XElement row, Line line, X style, X blank, bool always) =>
            sheet.Put(row, 4, Sheet.Value(line.Closing, true), style);

        foreach (var line in lines)
        {
            if (sheet.PutShared(line, AmountCells) || line.Kind != Kind.Member) continue;
            var row = sheet.Row();
            sheet.MemberCells(row, line);
            AmountCells(sheet, row, line, X.Amount, X.Center, true);
        }
        return sheet.Build();
    }
}
