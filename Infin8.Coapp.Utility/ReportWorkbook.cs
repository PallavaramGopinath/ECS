using System.Globalization;
using System.Xml.Linq;

namespace Infin8.Coapp.Utility;

public record SheetCell(object? Value, int Span = 1, string? NumberFormat = null, byte[]? Image = null);
public record SheetRow(List<SheetCell> Cells, bool Header = false, bool Emphasis = false);

public static class ReportWorkbook
{
    public static byte[] Write(IEnumerable<string> headings, double[] widths, IEnumerable<SheetRow> rows) =>
        Write(headings, widths, rows, landscape: false);

    public static byte[] Write(IEnumerable<string> headings, double[] widths, IEnumerable<SheetRow> rows, bool landscape)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var data = new XElement(ns + "sheetData");
        var formats = new List<(string Code, bool Bold)>();
        var merges = new List<XElement>();
        int rowNumber = 0;
        void AddRow(SheetRow row)
        {
            var element = new XElement(ns + "row", new XAttribute("r", ++rowNumber));
            int column = 0;
            foreach (var cell in row.Cells)
            {
                var reference = Column(column) + rowNumber;
                if (cell.Span > 1) merges.Add(new XElement(ns + "mergeCell",
                    new XAttribute("ref", reference + ":" + Column(column + cell.Span - 1) + rowNumber)));
                column += cell.Span;
                if (cell.Value == null) continue;
                var c = new XElement(ns + "c", new XAttribute("r", reference));
                var bold = row.Emphasis || row.Header;
                int Style(int fallback)
                {
                    if (string.IsNullOrEmpty(cell.NumberFormat)) return fallback;
                    string code = cell.NumberFormat == "d" ? "dd-mm-yyyy" : cell.NumberFormat.Replace("'₹'", "\"₹\"");
                    var format = (code, bold);
                    if (!formats.Contains(format)) formats.Add(format);
                    return 7 + formats.IndexOf(format);
                }
                if (cell.Value is DateTime date && date.Year >= 1900)
                    c.Add(new XAttribute("s", Style(5)), new XElement(ns + "v", date.ToOADate()));
                else if (cell.Value is int or long or decimal or double or float or short)
                    c.Add(new XAttribute("s", Style(cell.Value is decimal or double or float ? (bold ? 4 : 3) : (bold ? 1 : 0))),
                        new XElement(ns + "v", Convert.ToString(cell.Value, CultureInfo.InvariantCulture)));
                else
                    c.Add(new XAttribute("t", "inlineStr"), new XAttribute("s", bold ? 1 : 2),
                        new XElement(ns + "is", new XElement(ns + "t", Convert.ToString(cell.Value, CultureInfo.InvariantCulture))));
                element.Add(c);
            }
            data.Add(element);
        }
        // Headings span the table and are centred over it (style 6).
        foreach (var title in headings)
        {
            var reference = "A" + ++rowNumber;
            if (widths.Length > 1) merges.Add(new XElement(ns + "mergeCell", new XAttribute("ref", $"{reference}:{Column(widths.Length - 1)}{rowNumber}")));
            data.Add(new XElement(ns + "row", new XAttribute("r", rowNumber), new XElement(ns + "c", new XAttribute("r", reference),
                new XAttribute("t", "inlineStr"), new XAttribute("s", 6),
                new XElement(ns + "is", new XElement(ns + "t", title)))));
        }
        foreach (var row in rows) AddRow(row);
        var sheet = new XElement(ns + "worksheet", new XElement(ns + "cols", widths.Select((w, i) =>
            new XElement(ns + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1),
                new XAttribute("width", Math.Clamp(w * 15, 12, 90)), new XAttribute("customWidth", 1)))), data);
        if (merges.Count > 0) sheet.Add(new XElement(ns + "mergeCells", new XAttribute("count", merges.Count), merges));
        if (landscape)
        {
            sheet.AddFirst(new XElement(ns + "sheetPr", new XElement(ns + "pageSetUpPr", new XAttribute("fitToPage", 1))));
            sheet.Add(new XElement(ns + "pageSetup", new XAttribute("paperSize", 9), new XAttribute("orientation", "landscape"),
                new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)));
        }
        return SingleSheetWorkbook.Create("Report", sheet.ToString(SaveOptions.DisableFormatting), formats);
    }

    private static string Column(int n) => n < 26 ? ((char)('A' + n)).ToString() : Column(n / 26 - 1) + (char)('A' + n % 26);
}
