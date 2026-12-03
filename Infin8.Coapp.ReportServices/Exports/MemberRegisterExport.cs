using System.Globalization;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using SkiaSharp;

namespace Infin8.Coapp.Reporting;

/// <summary>
/// Member register (report 11), drawn without RDLC so it prints on any host. One member per page (A4 landscape):
/// particulars with photo, then the share-capital and dividend ledger with running balances, totals and signatures.
/// The workbook is a flat, filterable list of the same rows for reconciliation.
/// </summary>
public static class MemberRegisterExport
{
    /// <summary>Face value of one share, as in the TSIS register (amount / 10).</summary>
    public const double ShareFaceValue = 10;

    private const float PageWidth = 842, PageHeight = 595, Margin = 28, Bottom = PageHeight - 40;
    private const float ContentTop = 74, PanelHeight = 122, HeaderRow = 15, LineHeight = 15, TotalHeight = 17, SignatureBlock = 46;
    private const string AmountFormat = "#,##0.00";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // Date | Allotted No, Amount | Withdrawn No, Amount | Balance No, Amount | Dividend Calculated, Calc Date, Paid, Balance | Signature
    private static readonly float[] Widths = [62, 46, 74, 46, 74, 50, 80, 70, 62, 70, 74, 78];

    private sealed record Member(rptMemberRegister Particulars, List<rptMemberRegister> Movements);

    public static byte[] Write(string format, string society, string fromMemNo, string toMemNo, DateTime printedOn,
        IReadOnlyList<rptMemberRegister> rows, Func<string?, byte[]?> readPhoto,
        string? firstSignature, string? secondSignature, string? thirdSignature)
    {
        var members = rows.GroupBy(r => r.Mem_Id)
            .Select(g => new Member(g.First(), g.Where(r => r.Trn_Date.HasValue).ToList())).ToList();
        var range = fromMemNo == toMemNo ? $"Member No {fromMemNo}" : $"Member No {fromMemNo} to {toMemNo}";
        return format switch
        {
            "pdf" => Pdf(society, range, printedOn, members, readPhoto, [firstSignature, secondSignature, thirdSignature]),
            "xlsx" => Workbook(society, range, printedOn, members),
            _ => throw new ArgumentException("Unsupported member register format.", nameof(format))
        };
    }

    internal static double Shares(double amount) => amount / ShareFaceValue;

    private static string ShareText(double amount)
    {
        var shares = Math.Round(Shares(amount), 1);
        return shares.ToString(shares % 1 == 0 ? "#,##0" : "#,##0.0", Invariant);
    }

    private static string Amount(double value, bool blankWhenZero = true) =>
        blankWhenZero && Math.Abs(value) < 0.005 ? "" : value.ToString(AmountFormat, Invariant);

    private static string Date(DateTime? date) => date?.ToString("dd-MM-yyyy", Invariant) ?? "";

    /// <summary>UIDAI display rule: show only the last four digits of an Aadhaar number.</summary>
    internal static string MaskAadhaar(string? aadhaar)
    {
        var digits = new string((aadhaar ?? "").Where(char.IsDigit).ToArray());
        return digits.Length < 4 ? "" : "XXXX XXXX " + digits[^4..];
    }

    private static string Join(params string?[] parts) =>
        string.Join(", ", parts.Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)));

    private static string BirthText(rptMemberRegister m, DateTime asOn)
    {
        if (m.Dob is not { } dob || dob.Year < 1900) return "";
        var age = asOn.Year - dob.Year - (asOn.Date < dob.Date.AddYears(asOn.Year - dob.Year) ? 1 : 0);
        return age is > 0 and < 130 ? $"{dob:dd-MM-yyyy} (age {age})" : dob.ToString("dd-MM-yyyy", Invariant);
    }

    private static string NomineeText(rptMemberRegister m) =>
        string.IsNullOrWhiteSpace(m.NomineeName) ? "" :
        string.IsNullOrWhiteSpace(m.NomineeRelationship) ? m.NomineeName.Trim() : $"{m.NomineeName.Trim()} ({m.NomineeRelationship.Trim()})";

    // ------------------------------------------------------------------------------------------------ PDF

    private static byte[] Pdf(string society, string range, DateTime printedOn, List<Member> members,
        Func<string?, byte[]?> readPhoto, string?[] signatures)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 8.5f);
        using var bold = new SKFont(boldFace, 8.5f);
        using var label = new SKFont(face, 7.5f);
        using var title = new SKFont(boldFace, 13);
        using var subtitle = new SKFont(boldFace, 10);
        using var small = new SKFont(face, 7.5f);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var muted = new SKPaint { Color = new SKColor(90, 90, 90), IsAntialias = true };
        using var shade = new SKPaint { Color = new SKColor(231, 237, 242) };
        using var totalShade = new SKPaint { Color = new SKColor(245, 245, 245) };
        using var rule = new SKPaint { Color = new SKColor(160, 160, 160), Style = SKPaintStyle.Stroke, StrokeWidth = .6f };
        using var frame = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = .8f };

        void Text(SKCanvas canvas, string? text, float x, float baseline, float width, SKFont font, SKPaint paint,
            SKTextAlign align = SKTextAlign.Left)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text)) return;
            var anchor = align == SKTextAlign.Right ? x + width - 3 : align == SKTextAlign.Center ? x + width / 2 : x + 3;
            font.ScaleX = Math.Min(1, (width - 6) / Math.Max(1, font.MeasureText(text)));
            canvas.DrawText(text, anchor, baseline, align, font, paint);
            font.ScaleX = 1;
        }

        // Each page is a list of drawing steps, so the footer can carry the final page count.
        List<List<Action<SKCanvas>>> pages = [];
        List<SKImage> photos = [];
        float y = 0;
        void NewPage()
        {
            pages.Add([]);
            y = ContentTop;
            pages[^1].Add(c =>
            {
                Text(c, society, Margin, Margin + 13, PageWidth - 2 * Margin, title, ink, SKTextAlign.Center);
                Text(c, "MEMBER REGISTER", Margin, Margin + 29, PageWidth - 2 * Margin, subtitle, ink, SKTextAlign.Center);
                Text(c, range, Margin, Margin + 29, 260, small, muted);
                Text(c, $"Printed on {printedOn:dd-MM-yyyy}", PageWidth - Margin - 200, Margin + 29, 200, small, muted, SKTextAlign.Right);
                c.DrawLine(Margin, Margin + 36, PageWidth - Margin, Margin + 36, frame);
            });
        }
        void Draw(Action<SKCanvas> step) => pages[^1].Add(step);

        void TableHeader()
        {
            float top = y;
            Draw(c =>
            {
                c.DrawRect(Margin, top, Widths.Sum(), 2 * HeaderRow, shade);
                void Box(string text, int first, int span, int row, int rows)
                {
                    float left = Margin + Widths[..first].Sum(), width = Widths[first..(first + span)].Sum();
                    float boxTop = top + row * HeaderRow, height = rows * HeaderRow;
                    c.DrawRect(left, boxTop, width, height, rule);
                    Text(c, text, left, boxTop + height / 2 + 3, width, bold, ink, SKTextAlign.Center);
                }
                Box("Date", 0, 1, 0, 2);
                Box("Shares Allotted", 1, 2, 0, 1);
                Box("Shares Withdrawn", 3, 2, 0, 1);
                Box("Share Balance", 5, 2, 0, 1);
                Box("Dividend", 7, 4, 0, 1);
                Box("Signature", 11, 1, 0, 2);
                string[] second = ["No.", "Amount", "No.", "Amount", "No.", "Amount", "Calculated", "Calc. Date", "Paid", "Balance"];
                for (int i = 0; i < second.Length; i++) Box(second[i], i + 1, 1, 1, 1);
            });
            y += 2 * HeaderRow;
        }

        void TableRow(string?[] cells, bool emphasis)
        {
            float top = y, height = emphasis ? TotalHeight : LineHeight;
            Draw(c =>
            {
                if (emphasis) c.DrawRect(Margin, top, Widths.Sum(), height, totalShade);
                float x = Margin;
                for (int i = 0; i < Widths.Length; i++)
                {
                    c.DrawRect(x, top, Widths[i], height, rule);
                    var align = i is 0 or 8 ? SKTextAlign.Center : SKTextAlign.Right;
                    Text(c, cells[i], x, top + height / 2 + 3, Widths[i], emphasis ? bold : regular, ink, align);
                    x += Widths[i];
                }
            });
            y += height;
        }

        void Note(string text)
        {
            float top = y;
            Draw(c =>
            {
                c.DrawRect(Margin, top, Widths.Sum(), LineHeight + 4, rule);
                Text(c, text, Margin, top + LineHeight / 2 + 5, Widths.Sum(), regular, muted, SKTextAlign.Center);
            });
            y += LineHeight + 4;
        }

        void Particulars(rptMemberRegister m)
        {
            float top = y;
            const float photoWidth = 84, photoHeight = 104;
            var photo = PhotoImage(readPhoto(m.MemberPhoto), photoWidth, photoHeight);
            if (photo != null) photos.Add(photo);
            Draw(c =>
            {
                c.DrawRect(Margin, top, PageWidth - 2 * Margin, PanelHeight, frame);
                var box = SKRect.Create(Margin + 9, top + 9, photoWidth, photoHeight);
                c.DrawRect(box, rule);
                if (photo != null)
                {
                    float scale = Math.Min(box.Width / photo.Width, box.Height / photo.Height);
                    float w = photo.Width * scale, h = photo.Height * scale;
                    c.DrawImage(photo, SKRect.Create(box.MidX - w / 2, box.MidY - h / 2, w, h));
                }
                else Text(c, "No photo", box.Left, box.MidY + 3, box.Width, small, muted, SKTextAlign.Center);

                float columnsLeft = Margin + 106;
                float[] columnWidths = [175, 240, PageWidth - Margin - columnsLeft - 415 - 8];
                (string Label, string? Value, bool Strong)[][] columns =
                [
                    [("Member No", m.MemberNo, true), ("Personal No", m.PerNo, false), ("Token No", m.Token_PersonNo, false),
                     ("Smart Card No", m.SmartCardNo, false), ("Type / Status", Join(m.MemberTypeName, m.MemberStatusName), false)],
                    [("Name", m.MemberName, true), ("Father / Husband", m.FatherName, false), ("Date of Birth", BirthText(m, printedOn), false),
                     ("Admitted on", Date(m.AdmissionDate), false), ("Nominee", NomineeText(m), false)],
                    [("Mobile", m.MobileNo, false), ("PAN", m.PANNo, false), ("Aadhaar", MaskAadhaar(m.AadharNo), false)]
                ];
                float x = columnsLeft;
                for (int col = 0; col < columns.Length; col++)
                {
                    float line = top + 20;
                    const float labelWidth = 74;
                    if (col == 2)
                    {
                        // The address leads the third column on up to three lines (a longer one is squeezed into the
                        // third), taking the place of three particulars rows.
                        var address = Join(m.PreAdd1, m.PreAdd2, m.PreAdd3, m.Area_Name, m.PrePin);
                        var valueWidth = columnWidths[col] - labelWidth;
                        var lines = ReportFiles.Wrap(address, valueWidth - 6, regular);
                        if (lines.Count > 3) lines = [lines[0], lines[1], string.Join(" ", lines.Skip(2))];
                        Text(c, "Address", x, line, labelWidth, label, muted);
                        for (int i = 0; i < lines.Count; i++)
                            Text(c, lines[i], x + labelWidth, line + i * 12, valueWidth, regular, ink);
                        line += 3 * 17;
                    }
                    foreach (var (name, value, strong) in columns[col])
                    {
                        Text(c, name, x, line, labelWidth, label, muted);
                        Text(c, value, x + labelWidth, line, columnWidths[col] - labelWidth, strong ? bold : regular, ink);
                        line += 17;
                    }
                    x += columnWidths[col];
                }
            });
            y += PanelHeight + 10;
        }

        void MemberStrip(rptMemberRegister m)
        {
            float top = y;
            Draw(c => Text(c, $"{m.MemberNo?.Trim()}  ·  {m.MemberName?.Trim()}  (continued)", Margin, top + 11, PageWidth - 2 * Margin, bold, ink));
            y += 18;
        }

        void Signatures()
        {
            float top = y + 30;
            Draw(c =>
            {
                float width = (PageWidth - 2 * Margin) / 3;
                SKTextAlign[] aligns = [SKTextAlign.Left, SKTextAlign.Center, SKTextAlign.Right];
                for (int i = 0; i < 3; i++)
                    Text(c, signatures[i], Margin + i * width, top + 10, width, bold, ink, aligns[i]);
            });
            y += SignatureBlock;
        }

        foreach (var member in members)
        {
            var m = member.Particulars;
            NewPage();
            Particulars(m);
            TableHeader();
            if (member.Movements.Count == 0) Note("No share transactions recorded.");
            foreach (var row in member.Movements)
            {
                if (y + LineHeight > Bottom)
                {
                    NewPage();
                    MemberStrip(m);
                    TableHeader();
                }
                TableRow([
                    Date(row.Trn_Date),
                    row.Rpt_Amt == 0 ? "" : ShareText(row.Rpt_Amt), Amount(row.Rpt_Amt),
                    row.Pmt_Amt == 0 ? "" : ShareText(row.Pmt_Amt), Amount(row.Pmt_Amt),
                    ShareText(row.Bal_Amt), Amount(row.Bal_Amt, blankWhenZero: false),
                    Amount(row.IntCalc_Amt), Date(row.IntCalc_Date), Amount(row.IntPaid_Amt),
                    Amount(row.Int_Bal, blankWhenZero: false), ""
                ], emphasis: false);
            }
            if (y + TotalHeight + SignatureBlock > Bottom)
            {
                NewPage();
                MemberStrip(m);
                TableHeader();
            }
            if (member.Movements.Count > 0)
            {
                var allotted = member.Movements.Sum(r => r.Rpt_Amt);
                var withdrawn = member.Movements.Sum(r => r.Pmt_Amt);
                var last = member.Movements[^1];
                TableRow([
                    "Total", ShareText(allotted), Amount(allotted, false), ShareText(withdrawn), Amount(withdrawn, false),
                    ShareText(last.Bal_Amt), Amount(last.Bal_Amt, false),
                    Amount(member.Movements.Sum(r => r.IntCalc_Amt), false), "", Amount(member.Movements.Sum(r => r.IntPaid_Amt), false),
                    Amount(last.Int_Bal, false), ""
                ], emphasis: true);
            }
            Signatures();
        }
        if (pages.Count == 0)
        {
            NewPage();
            Note("No members in this range.");
        }

        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        {
            for (int i = 0; i < pages.Count; i++)
            {
                var canvas = document.BeginPage(PageWidth, PageHeight);
                foreach (var step in pages[i]) step(canvas);
                Text(canvas, $"Page {i + 1} of {pages.Count}", PageWidth - Margin - 120, PageHeight - 18, 120, small, muted, SKTextAlign.Right);
                document.EndPage();
            }
            document.Close();
        }
        foreach (var photo in photos) photo.Dispose();
        return stream.ToArray();
    }

    /// <summary>
    /// Downscales a member photo to twice its printed size and re-encodes it as JPEG, so the PDF embeds a small image
    /// instead of the full upload; a register of 500 members stays a few megabytes.
    /// </summary>
    private static SKImage? PhotoImage(byte[]? data, float boxWidth, float boxHeight)
    {
        if (data == null || data.Length == 0) return null;
        using var source = SKBitmap.Decode(data);
        if (source == null || source.Width == 0 || source.Height == 0) return null;
        float scale = Math.Min(1, Math.Min(2 * boxWidth / source.Width, 2 * boxHeight / source.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        using var resized = source.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) ?? source.Copy();
        using var image = SKImage.FromBitmap(resized);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 82);
        return jpeg == null ? null : SKImage.FromEncodedData(jpeg);
    }

    // ------------------------------------------------------------------------------------------------ Excel

    private static byte[] Workbook(string society, string range, DateTime printedOn, List<Member> members)
    {
        static SheetCell Money(double value) => new(value, NumberFormat: AmountFormat);
        static SheetCell MoneyOrBlank(double value) => Math.Abs(value) < 0.005 ? new(null) : Money(value);
        static SheetCell Count(double amount)
        {
            var shares = Math.Round(Shares(amount), 1);
            return new(shares, NumberFormat: shares % 1 == 0 ? "#,##0" : "#,##0.0");
        }
        static SheetCell CountOrBlank(double amount) => Math.Abs(amount) < 0.005 ? new(null) : Count(amount);
        static SheetCell When(DateTime? date) => date is { Year: >= 1900 } d ? new(d, NumberFormat: "dd-MM-yyyy") : new(null);
        // Member numbers keep their leading zeros as text.
        static SheetCell Text(string? value) => new(string.IsNullOrWhiteSpace(value) ? null : value.Trim());

        List<SheetRow> sheet =
        [
            new([new("Member No"), new("Personal No"), new("Member Name"), new("Date"),
                new("Shares Allotted"), new("Allotted Amount"), new("Shares Withdrawn"), new("Withdrawn Amount"),
                new("Share Balance"), new("Balance Amount"), new("Dividend Calculated"), new("Calc. Date"),
                new("Dividend Paid"), new("Dividend Balance")], Header: true)
        ];
        double allAllotted = 0, allWithdrawn = 0, allBalance = 0, allCalculated = 0, allPaid = 0, allDividend = 0;
        foreach (var member in members)
        {
            var m = member.Particulars;
            if (member.Movements.Count == 0)
            {
                sheet.Add(new([Text(m.MemberNo), Text(m.PerNo), Text(m.MemberName), new("No share transactions"),
                    new(null), new(null), new(null), new(null), Count(0), Money(0), new(null), new(null), new(null), Money(0)]));
                continue;
            }
            foreach (var r in member.Movements)
                sheet.Add(new([Text(m.MemberNo), Text(m.PerNo), Text(m.MemberName), When(r.Trn_Date),
                    CountOrBlank(r.Rpt_Amt), MoneyOrBlank(r.Rpt_Amt), CountOrBlank(r.Pmt_Amt), MoneyOrBlank(r.Pmt_Amt),
                    Count(r.Bal_Amt), Money(r.Bal_Amt), MoneyOrBlank(r.IntCalc_Amt), When(r.IntCalc_Date),
                    MoneyOrBlank(r.IntPaid_Amt), Money(r.Int_Bal)]));

            var allotted = member.Movements.Sum(r => r.Rpt_Amt);
            var withdrawn = member.Movements.Sum(r => r.Pmt_Amt);
            var calculated = member.Movements.Sum(r => r.IntCalc_Amt);
            var paid = member.Movements.Sum(r => r.IntPaid_Amt);
            var last = member.Movements[^1];
            sheet.Add(new([Text(m.MemberNo), Text(m.PerNo), Text(m.MemberName), new("Total"),
                Count(allotted), Money(allotted), Count(withdrawn), Money(withdrawn), Count(last.Bal_Amt), Money(last.Bal_Amt),
                Money(calculated), new(null), Money(paid), Money(last.Int_Bal)], Emphasis: true));
            allAllotted += allotted; allWithdrawn += withdrawn; allBalance += last.Bal_Amt;
            allCalculated += calculated; allPaid += paid; allDividend += last.Int_Bal;
        }
        sheet.Add(new([new(null), new(null), new($"Grand total ({members.Count} member{(members.Count == 1 ? "" : "s")})"), new(null),
            Count(allAllotted), Money(allAllotted), Count(allWithdrawn), Money(allWithdrawn), Count(allBalance), Money(allBalance),
            Money(allCalculated), new(null), Money(allPaid), Money(allDividend)], Emphasis: true));

        string[] headings = [society, "Member Register", range, $"Printed on {printedOn:dd-MM-yyyy}"];
        double[] widths = [.8, .8, 2.2, .85, .8, 1, .8, 1, .8, 1, 1, .85, 1, 1];
        return ReportWorkbook.Write(headings, widths, sheet, landscape: true);
    }
}
