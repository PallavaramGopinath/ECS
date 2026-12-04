using System.Xml.Linq;
using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.MemberRegister;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Members list as on a date (report 10), on A4 portrait: a band per member type, one line per member with the
/// father's name and address, the member count per type and in all, and signatures. Page, heading, totals and
/// workbook styles come from <see cref="MemberRegister"/>.
/// </summary>
public static class MemberListExport
{
    private const int FatherColumn = 4, AddressColumn = 5;

    public static byte[] Write(string format, string society, string? address, string branch, DateTime asOn, int memberStatus,
        IReadOnlyList<rptMemberList> rows, string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var heading = Heading.Create(society, address, "Members List", $"As on {asOn:dd-MM-yyyy} · {StatusText(memberStatus)}", branch,
            firstSignature, secondSignature, thirdSignature);
        // Sl No, Member No, Per No, Member Name, Father Name, Address. No amounts, so no note.
        var layout = new Layout("Members List", [24, 44, 42, 120, 105, 204], [6, 11, 10, 30, 26, 60],
            ["Sl\nNo", "Member\nNo", "Per\nNo", "Member Name", "Father Name", "Address"],
            [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left],
            FirstAmount: 6, AbstractHeader: [(0, 6, "Member type")],
            NoteCell: (4, 2), SignatureCells: [(0, 2), (3, 1), (5, 1)], Note: null);
        var lines = BuildLines(asOn, rows, heading);
        return format switch
        {
            "pdf" => Pdf(heading, layout, lines),
            "xlsx" => Workbook(heading, layout, lines),
            _ => throw new ArgumentException("Unsupported statement format.", nameof(format))
        };
    }

    internal static string StatusText(int memberStatus) => memberStatus switch
    {
        1 => "Active members",
        2 => "Non-active members",
        _ => "Active and non-active members"
    };

    internal static string TypeName(int memberType) => memberType switch
    {
        1 => "A Class Member",
        2 => "Associate Member",
        3 => "Non Member",
        4 => "Staff",
        _ => $"Member type {memberType}"
    };

    // "12, GANDHI STREET, PADI, CHENNAI - 600050": address lines and area once each, then the pincode.
    internal static string AddressText(string? pincode, params string?[] parts)
    {
        var text = string.Join(", ", parts.Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase));
        var pin = pincode?.Trim();
        return string.IsNullOrEmpty(pin) ? text : text.Length > 0 ? $"{text} - {pin}" : pin;
    }

    private static List<Line> BuildLines(DateTime asOn, IReadOnlyList<rptMemberList> rows, Heading heading)
    {
        List<Line> lines = [];
        if (rows.Count == 0)
        {
            lines.Add(new(Kind.Empty, 0) { Label = $"No members as on {asOn:dd-MM-yyyy} for this selection." });
            return lines;
        }

        var types = rows.GroupBy(r => r.MemberType).OrderBy(t => t.Key).ToList();
        int group = 0;
        foreach (var type in types)
        {
            var name = TypeName(type.Key);
            lines.Add(new(Kind.Ledger, group + 1) { Label = name });
            int serial = 0;
            foreach (var member in ByMemberNo(type, r => r.MemberNo, r => r.Mem_Id))
            {
                group++;
                lines.Add(new(Kind.Member, group)
                {
                    Serial = ++serial, MemberNo = member.MemberNo?.Trim(), PerNo = member.PerNo?.Trim(), Name = member.MemberName?.Trim(),
                    Texts = [null, null, null, null, member.FatherName?.Trim(),
                        AddressText(member.PrePin, member.PreAdd1, member.PreAdd2, member.PreAdd3, member.AreaName)]
                });
            }
            var single = types.Count == 1;
            lines.Add(new(single ? Kind.GrandTotal : Kind.LedgerTotal, group)
            {
                Label = $"{(single ? "Grand total" : "Total")} — {name} ({Members(serial)})"
            });
        }

        group++;
        lines.Add(new(Kind.Spacer, group));
        if (types.Count > 1)
            lines.Add(new(Kind.GrandTotal, group) { Label = $"Grand total ({Members(rows.Select(r => r.Mem_Id).Distinct().Count())})" });
        if (heading.Signatures.Any(s => !string.IsNullOrEmpty(s))) lines.Add(new(Kind.Signatures, group));
        return lines;
    }

    private static byte[] Pdf(Heading heading, Layout layout, List<Line> lines)
    {
        using var pdf = new MemberRegister.Pdf(heading, layout);

        static void NoAmounts(SKCanvas canvas, Line line, float baseline, SKFont font, bool always) { }

        void Detail(SKCanvas canvas, Line line, Line? next, float y, float h)
        {
            if (line.Kind != Kind.Member) return;
            var baseline = y + 9.2f;
            pdf.Verticals(canvas, y, h, [1, 2, 3, 4, 5]);
            pdf.MemberCells(canvas, line, baseline);
            pdf.WrappedCell(canvas, line.Texts?[FatherColumn], FatherColumn, baseline);
            pdf.WrappedCell(canvas, line.Texts?[AddressColumn], AddressColumn, baseline);
            canvas.DrawLine(Left, y + h, pdf.Right, y + h, next == null ? pdf.Ink.Medium : pdf.Ink.Light);
        }

        return pdf.Write(lines, NoAmounts, Detail,
            line => line.Kind == Kind.Member ? pdf.WrappedHeight(line, NameColumn, FatherColumn, AddressColumn) : null);
    }

    private static byte[] Workbook(Heading heading, Layout layout, List<Line> lines)
    {
        var sheet = new Sheet(heading, layout);

        static void NoAmounts(Sheet sheet, XElement row, Line line, X style, X blank, bool always) { }

        foreach (var line in lines)
        {
            if (sheet.PutShared(line, NoAmounts) || line.Kind != Kind.Member) continue;
            var row = sheet.Row();
            sheet.MemberCells(row, line);
            sheet.Put(row, FatherColumn, line.Texts?[FatherColumn], X.Text);
            sheet.Put(row, AddressColumn, line.Texts?[AddressColumn], X.Text);
        }
        return sheet.Build();
    }
}
