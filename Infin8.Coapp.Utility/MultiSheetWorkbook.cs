using System.IO.Compression;
using System.Security;
using System.Text;

namespace Infin8.Coapp.Utility
{
    /// <summary>One worksheet of a <see cref="MultiSheetWorkbook"/>. A hidden sheet is still read by Excel formulas and readers.</summary>
    public sealed record WorkbookSheet(string Name, string WorksheetXml, bool Hidden = false);

    /// <summary>
    /// An .xlsx with several worksheets and one shared styles part, written without a package (like
    /// <see cref="SingleSheetWorkbook"/>). Used by <see cref="ReportWorkbook.Write(IReadOnlyList{ReportSheet})"/>.
    /// </summary>
    public static class MultiSheetWorkbook
    {
        public static byte[] Create(IReadOnlyList<WorkbookSheet> sheets, string stylesXml)
        {
            if (sheets.Count == 0) throw new ArgumentException("A workbook needs at least one sheet.", nameof(sheets));
            if (sheets.All(s => s.Hidden)) throw new ArgumentException("A workbook needs at least one visible sheet.", nameof(sheets));
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var overrides = string.Concat(sheets.Select((_, i) =>
                    $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"));
                SingleSheetWorkbook.Add(zip, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                    overrides +
                    "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                    "</Types>");
                SingleSheetWorkbook.Add(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");
                // The first visible sheet opens; Excel refuses a workbook whose active tab is hidden.
                int active = sheets.ToList().FindIndex(s => !s.Hidden);
                var entries = string.Concat(sheets.Select((s, i) =>
                    $"<sheet name=\"{SecurityElement.Escape(s.Name)}\" sheetId=\"{i + 1}\"{(s.Hidden ? " state=\"hidden\"" : "")} r:id=\"rId{i + 1}\"/>"));
                SingleSheetWorkbook.Add(zip, "xl/workbook.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    $"<bookViews><workbookView activeTab=\"{active}\" firstSheet=\"{active}\"/></bookViews>" +
                    $"<sheets>{entries}</sheets></workbook>");
                var rels = new StringBuilder();
                for (int i = 0; i < sheets.Count; i++)
                    rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
                rels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
                SingleSheetWorkbook.Add(zip, "xl/_rels/workbook.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + rels + "</Relationships>");
                SingleSheetWorkbook.Add(zip, "xl/styles.xml", stylesXml);
                for (int i = 0; i < sheets.Count; i++)
                    SingleSheetWorkbook.Add(zip, $"xl/worksheets/sheet{i + 1}.xml", sheets[i].WorksheetXml);
            }
            return ms.ToArray();
        }
    }
}
