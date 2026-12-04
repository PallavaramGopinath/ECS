using System.Globalization;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Members voters list as on a date (report 121), on A4 landscape: members whose share capital is at least the
/// minimum, a band per member type, the particulars the election needs, the share capital, the member count and
/// share capital per type and in all, and signatures. Aadhaar numbers print masked to the last four digits.
/// Page, heading, totals and workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class MemberVotersListExport
{
    private const int FatherColumn = 4, GenderColumn = 5, BirthColumn = 6, AddressColumn = 7, VillageColumn = 8, MobileColumn = 9,
        CasteColumn = 10, CommunityColumn = 11, AadhaarColumn = 12, SmartCardColumn = 13, AdmissionColumn = 14, ShareColumn = 15;
    private static readonly int[] Wrapping = [NameColumn, FatherColumn, AddressColumn, VillageColumn, MobileColumn, CasteColumn,
        CommunityColumn, SmartCardColumn];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static byte[] Write(string format, string society, string? address, string branch, DateTime asOn, int memberStatus,
        double minimumShareCapital, IReadOnlyList<rptMemberVoutersList> rows, string? firstSignature, string? secondSignature,
        string? thirdSignature)
    {
        var heading = Heading.Create(society, address, "Members Voters List",
            $"As on {asOn:dd-MM-yyyy} · {MemberListExport.StatusText(memberStatus)} with share capital of at least {Amount(minimumShareCapital)}",
            branch, firstSignature, secondSignature, thirdSignature);
        var layout = new Layout("Voters List",
            [20, 36, 34, 82, 78, 26, 44, 112, 44, 48, 32, 38, 56, 40, 44, 52],
            [5, 9, 8, 24, 22, 7, 11, 36, 13, 13, 10, 12, 16, 14, 11, 14],
            ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Father Name", "Gender", "Date of\nBirth", "Address", "Village",
                "Mobile No", "Caste", "Community", "Aadhaar No", "Smart\nCard No", "Admission\nDate", "Share\nCapital"],
            [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Center,
                SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left,
                SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Center, SKTextAlign.Right],
            FirstAmount: ShareColumn, AbstractHeader: [(0, ShareColumn, "Member type"), (ShareColumn, 1, "Share\nCapital")],
            NoteCell: (13, 3), SignatureCells: [(0, 4), (7, 2), (13, 3)], Landscape: true);
        var lines = BuildLines(asOn, minimumShareCapital, rows, heading);
        return format switch
        {
            "pdf" => Pdf(heading, layout, lines),
            "xlsx" => Workbook(heading, layout, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    private static string Date(DateTime? date) => date is { Year: >= 1900 } d ? d.ToString("dd-MM-yyyy", Invariant) : "";

    private static string Gender(int gender) => gender switch { 1 => "Male", 2 => "Female", _ => "" };

    private static List<Line> BuildLines(DateTime asOn, double minimum, IReadOnlyList<rptMemberVoutersList> rows, Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No member has share capital of at least {Amount(minimum)} as on {asOn:dd-MM-yyyy}." });
            return lines;
        }

        var types = rows.GroupBy(r => r.MemberType).OrderBy(t => t.Key).ToList();
        int group = 0;
        foreach (var type in types)
        {
            var name = MemberListExport.TypeName(type.Key);
            lines.Add(new(Kind.Ledger, group + 1) { Label = name });
            int serial = 0;
            double total = 0;
            foreach (var m in ByMemberNo(type, r => r.MemberNo, r => r.Mem_Id))
            {
                group++;
                var share = Round(m.ShareCapital);
                lines.Add(new(Kind.Member, group)
                {
                    Serial = ++serial, MemberNo = m.MemberNo?.Trim(), PerNo = m.PerNo?.Trim(), Name = m.MemberName?.Trim(), Closing = share,
                    Texts = [null, null, null, null, m.FatherName?.Trim(), Gender(m.Gender), Date(m.Dob),
                        MemberListExport.AddressText(m.PrePin, m.PreAdd1, m.PreAdd2, m.PreAdd3), m.AreaName?.Trim(), m.MobileNo?.Trim(),
                        m.Caste?.Trim(), m.Community?.Trim(), MemberRegisterExport.MaskAadhaar(m.AadharNo), m.SmartCardNo?.Trim(),
                        Date(m.Admissiondate), null]
                });
                total += share;
            }
            var single = types.Count == 1;
            lines.Add(new(single ? Kind.GrandTotal : Kind.LedgerTotal, group)
            {
                Label = $"{(single ? "Grand total" : "Total")} — {name} ({Members(serial)})", Closing = Round(total)
            });
        }

        group++;
        lines.Add(new(Kind.Spacer, group));
        if (types.Count > 1)
            lines.Add(new(Kind.GrandTotal, group)
            {
                Label = $"Grand total ({Members(rows.Select(r => r.Mem_Id).Distinct().Count())})",
                Closing = Round(rows.Sum(r => Round(r.ShareCapital)))
            });
        lines.Add(new(Kind.Note, group)
        {
            Label = $"Lists members whose valid share capital as on {asOn:dd-MM-yyyy} is at least {Amount(minimum)}. " +
                    "Aadhaar numbers show the last four digits only."
        });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static byte[] Pdf(Heading heading, Layout layout, List<Line> lines)
    {
        using var pdf = new MemberRegister.Pdf(heading, layout);
        // Sixteen columns: a half-point smaller body than the portrait registers, so dates and numbers fit unsqueezed.
        pdf.Fonts.Body.Size = 7.5f;

        void Amounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always) =>
            pdf.Cell(canvas, Amount(line.Closing, true), ShareColumn, baseline, SKTextAlign.Right, font);

        void Detail(SKCanvas canvas, Line line, Line? next, float y, float h)
        {
            if (line.Kind != Kind.Member) return;
            var baseline = y + 9.2f;
            pdf.Verticals(canvas, y, h, Enumerable.Range(1, ShareColumn));
            pdf.MemberCells(canvas, line, baseline);
            foreach (var column in Wrapping.Where(c => c != NameColumn))
                pdf.WrappedCell(canvas, line.Texts?[column], column, baseline);
            foreach (var column in new[] { GenderColumn, BirthColumn, AdmissionColumn })
                pdf.Cell(canvas, line.Texts?[column] ?? "", column, baseline, SKTextAlign.Center, pdf.Fonts.Body);
            pdf.Cell(canvas, line.Texts?[AadhaarColumn] ?? "", AadhaarColumn, baseline, SKTextAlign.Left, pdf.Fonts.Body);
            Amounts(canvas, line, baseline, pdf.Fonts.Body, true);
            canvas.DrawLine(Left, y + h, pdf.Right, y + h, next == null ? pdf.Ink.Medium : pdf.Ink.Light);
        }

        return pdf.Write(lines, Amounts, Detail, line => line.Kind == Kind.Member ? pdf.WrappedHeight(line, Wrapping) : null);
    }

    private static byte[] Workbook(Heading heading, Layout layout, List<Line> lines)
    {
        var sheet = new Sheet(heading, layout);

        static void AmountCells(Sheet sheet, XElement row, Line line, X style, X blank, bool always) =>
            sheet.Put(row, ShareColumn, Sheet.Value(line.Closing, true), style);

        static DateTime? SheetDate(string? text) =>
            DateTime.TryParseExact(text, "dd-MM-yyyy", Invariant, DateTimeStyles.None, out var date) ? date : null;

        foreach (var line in lines)
        {
            if (sheet.PutShared(line, AmountCells) || line.Kind != Kind.Member) continue;
            var row = sheet.Row();
            sheet.MemberCells(row, line);
            for (var column = FatherColumn; column < ShareColumn; column++)
            {
                if (column is BirthColumn or AdmissionColumn)
                {
                    var date = SheetDate(line.Texts?[column]);
                    sheet.Put(row, column, date, date == null ? X.Center : X.Date);
                }
                else sheet.Put(row, column, line.Texts?[column], column == GenderColumn ? X.Center : X.Text);
            }
            AmountCells(sheet, row, line, X.Amount, X.Center, true);
        }
        return sheet.Build();
    }
}
