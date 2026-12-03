using Infin8.Coapp.Dto;
using SkiaSharp;
using static Infin8.Coapp.Reporting.RegisterLayout;

namespace Infin8.Coapp.Reporting;

public static class BalanceSheetExport
{
    private const float Top = 72, Bottom = 770, RowHeight = 18;
    private static readonly float[] Widths = [58, 85.5f, 34.5f, 174, 72, 72];

    public static byte[] Write(string format, string society, DateTime from, DateTime to,
        IReadOnlyList<rptFinBalanceSheet> balances)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var boldFace = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        using var regular = new SKFont(face, 10);
        using var bold = new SKFont(boldFace, 10);
        List<List<Row>> pages = [];
        List<Row> page = [];
        float y = Top;
        int serial = 0;

        float TextHeight(string? text, float width, SKFont font) =>
            Math.Max(RowHeight, 3 + 12 * ReportFiles.Wrap(text ?? "", width - 4, font).Count);

        void Add(Row row)
        {
            page.Add(row);
            y += row.Height;
        }

        void StartPage()
        {
            page = [];
            pages.Add(page);
            y = Top;
            if (pages.Count == 1)
            {
                Add(new(5));
                Add(new(TextHeight(society, Widths.Sum(), bold) + 13, new Cell(society, Style.Title, 6)));
            }
            Add(new(RowHeight, new(null), new(null), new("Sl No", Style.Heading), new("Ledger Name", Style.Heading),
                new(from, Style.DateHeading), new(to, Style.DateHeading)));
        }

        // Add a label to the left of the detail rows it spans on this physical page.
        void LabelRows(int first, string? label, Style style)
        {
            var row = page[first];
            page[first] = new Row(row.Height, [new(label, style, RowSpan: page.Count - first), .. row.Cells])
                { FirstColumn = row.FirstColumn - 1 };
        }

        foreach (var section in balances.GroupBy(b => b.Fnl_Id).OrderBy(g => g.Key))
        {
            var isAsset = section.Key == 1;
            var sectionName = section.First().Fnl_Name ?? (isAsset ? "Assets" : "Liabilities");
            int sectionStart = 0;
            void StartSectionPage()
            {
                StartPage();
                sectionStart = page.Count;
                Add(new Row(RowHeight, new(null), new(null), new(null), new(null), new(null)) { FirstColumn = 1 });
            }

            StartSectionPage();
            var groups = section.GroupBy(b => b.Grp_Id)
                .OrderBy(g => g.First().Grp_Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Key);
            int remaining = section.Count();
            foreach (var group in groups)
            {
                var name = group.First().Grp_Name;
                var labelHeight = TextHeight(name, Widths[1], bold);
                var ledgers = group.ToList();
                int index = 0;
                while (index < ledgers.Count)
                {
                    float Height(int i) => TextHeight(ledgers[i].Led_Name, Widths[3], regular);
                    var headingHeight = index == 0 ? RowHeight : 0;
                    // Keep a new group with its first ledger, and the section totals with its last.
                    float Needed(int i, float chunkHeight) => Math.Max(labelHeight, chunkHeight + Height(i))
                        + (remaining == 1 ? 3 * RowHeight : 0);
                    if (y + Needed(index, headingHeight) > Bottom)
                    {
                        LabelRows(sectionStart, sectionName, Style.Section);
                        StartSectionPage();
                    }

                    var first = page.Count;
                    var chunkTop = y;
                    if (index == 0)
                        Add(new Row(RowHeight, new Cell(null, Span: 4)) { FirstColumn = 2 });
                    do
                    {
                        var ledger = ledgers[index];
                        Add(new Row(Height(index), new(++serial, Style.Serial), new(ledger.Led_Name),
                            new(ledger.OB_Amt, Style.Amount), new(ledger.CB_Amt, Style.Amount)) { FirstColumn = 2 });
                        index++;
                        remaining--;
                    } while (index < ledgers.Count && chunkTop + Needed(index, y - chunkTop) <= Bottom);

                    var extra = Math.Max(0, labelHeight - (y - chunkTop));
                    page[^1] = page[^1] with { Height = page[^1].Height + extra };
                    y += extra;
                    LabelRows(first, name, Style.Month);
                }
            }

            void Summary(string label, double? opening, double closing) =>
                Add(new Row(RowHeight, new(label, Style.Heading), new(null), new(null),
                    new(opening, Style.BoldAmount), new(closing, Style.BoldAmount)) { FirstColumn = 1 });
            var opening = section.Sum(b => (decimal)b.OB_Amt);
            var closing = section.Sum(b => (decimal)b.CB_Amt);
            var adjustment = isAsset ? section.First().Loss : section.First().Profit;
            Summary("Total", (double)opening, (double)closing);
            Summary(isAsset ? "Loss" : "Profit", null, adjustment);
            Summary("GRAND TOTAL", null, (double)(closing + (decimal)adjustment));
            LabelRows(sectionStart, sectionName, Style.Section);
        }

        if (pages.Count == 0)
        {
            StartPage();
            Add(new(RowHeight, new Cell("No ledger balances for the selected period.", Span: 6)));
        }
        return new RegisterLayout("Balance Sheet", 39, Top, Widths).Write(format, pages, regular, bold);
    }
}
