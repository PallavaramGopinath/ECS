using System.Globalization;
using System.Text;
using System.Text.Json;
using ExcelDataReader;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>One staged data row: its Excel row number and its non-blank cells as raw text, by column key.</summary>
    public sealed record OnbStagedRow(int ExcelRow, Dictionary<string, string> Cells)
    {
        public string? this[string header] => Cells.TryGetValue(OnboardingSchema.Key(header), out var v) ? v : null;
    }

    /// <summary>What the reader found on a sheet besides its rows; stored as <c>onb_upload.sheet_columns</c>.</summary>
    public sealed class OnbSheetLayout
    {
        public List<string> Columns { get; set; } = [];
        public List<string> Unknown { get; set; } = [];
        public List<string> Merged { get; set; } = [];
        /// <summary>Data rows read (blank rows not counted).</summary>
        public int Rows { get; set; }
    }

    /// <summary>One data sheet as staged: layout and rows.</summary>
    public sealed class OnbStagedSheet
    {
        public required string Id { get; init; }
        public OnbSheetLayout Layout { get; init; } = new();
        public List<OnbStagedRow> Rows { get; init; } = [];
    }

    /// <summary>A workbook as staged: what the validator works from, with or without the original file.</summary>
    public sealed class OnbStagedWorkbook
    {
        public required string Code { get; init; }
        public decimal? UploadId { get; init; }
        public Dictionary<string, OnbStagedSheet> Sheets { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public string LayoutJson() => JsonSerializer.Serialize(Sheets.ToDictionary(s => s.Key, s => s.Value.Layout));

        public static Dictionary<string, OnbSheetLayout> ParseLayout(string? json) =>
            string.IsNullOrWhiteSpace(json) ? new() :
            JsonSerializer.Deserialize<Dictionary<string, OnbSheetLayout>>(json) ?? new();
    }

    public sealed class OnbReadResult
    {
        /// <summary>Set when the file cannot be staged at all (wrong workbook, society or version; unreadable; too big).</summary>
        public string? Fatal { get; set; }
        public string? TemplateVersion { get; set; }
        public OnbStagedWorkbook? Workbook { get; set; }
    }

    /// <summary>
    /// Reads an onboarding workbook (spec 37 §5): <c>.xlsx</c> only. The hidden <c>_template</c> sheet must name this
    /// workbook, this society and the current template version. Each data sheet is found by the id that starts its tab name;
    /// headers in row 1 are matched by name ignoring case, spaces and punctuation; data starts in row 2; blank rows are
    /// skipped. Cells are kept raw (numbers in invariant form, dates as yyyy-MM-dd, error cells as <c>#ERR:</c>) so the
    /// validator can parse them again whenever the session is re-validated. No database.
    /// </summary>
    public static class OnboardingWorkbookReader
    {
        public const long MaxFileBytes = 10 * 1024 * 1024;
        public const int MaxRowsPerSheet = 50_000;
        public const string ErrorPrefix = "#ERR:";

        static OnboardingWorkbookReader()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static OnbReadResult Read(Stream stream, string fileName, OnbWorkbook workbook, string brCode)
        {
            var result = new OnbReadResult();
            if (!string.Equals(Path.GetExtension(fileName ?? ""), ".xlsx", StringComparison.OrdinalIgnoreCase))
                return Fail(result, "Upload the workbook as an Excel .xlsx file, as downloaded from this page.");
            if (stream.CanSeek && stream.Length > MaxFileBytes)
                return Fail(result, "The file is larger than 10 MB.");

            var template = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var staged = new OnbStagedWorkbook { Code = workbook.Code };
            try
            {
                using var reader = ExcelReaderFactory.CreateOpenXmlReader(stream);
                do
                {
                    var tab = (reader.Name ?? "").Trim();
                    if (string.Equals(tab, OnboardingSchema.TemplateSheet, StringComparison.OrdinalIgnoreCase))
                    {
                        while (reader.Read())
                        {
                            var k = Raw(reader, 0);
                            if (k != null) template[k] = Raw(reader, 1) ?? "";
                        }
                        continue;
                    }
                    var id = tab.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    var sheet = workbook.Sheet(id);
                    if (sheet == null || staged.Sheets.ContainsKey(sheet.Id)) continue;   // Instructions, Lists, extra tabs
                    var fatal = ReadSheet(reader, sheet, out var stagedSheet);
                    if (fatal != null) return Fail(result, $"Sheet {tab}: {fatal}");
                    staged.Sheets[sheet.Id] = stagedSheet;
                } while (reader.NextResult());
            }
            catch (Exception ex)
            {
                return Fail(result, $"The file could not be read as an Excel workbook ({ex.GetBaseException().Message}).");
            }

            if (!template.TryGetValue("Workbook", out var code) || !template.TryGetValue("BrCode", out var society))
                return Fail(result, "This is not an onboarding template. Download the template from this page, fill it in and upload it.");
            if (!string.Equals(code, workbook.Code, StringComparison.OrdinalIgnoreCase))
                return Fail(result, $"This is the {Title(code)} workbook, not the {workbook.Title} workbook. Upload it on its own step.");
            if (!string.Equals(society, brCode, StringComparison.OrdinalIgnoreCase))
                return Fail(result, $"This template was generated for society {society}, not {brCode}.");
            template.TryGetValue("Version", out var version);
            result.TemplateVersion = version;
            if (version != OnboardingSchema.TemplateVersion)
                return Fail(result, $"This template is version {version}; the current version is {OnboardingSchema.TemplateVersion}. " +
                    "Download the template again and copy your rows into it.");
            result.Workbook = staged;
            return result;
        }

        private static string? ReadSheet(IExcelDataReader reader, OnbSheet sheet, out OnbStagedSheet staged)
        {
            staged = new OnbStagedSheet { Id = sheet.Id };
            var layout = staged.Layout;
            foreach (var m in reader.MergeCells ?? [])
                layout.Merged.Add($"{ColumnName(m.FromColumn)}{m.FromRow + 1}:{ColumnName(m.ToColumn)}{m.ToRow + 1}");

            var columns = new Dictionary<int, string>();
            int rowIndex = -1;
            while (reader.Read())
            {
                rowIndex++;
                if (rowIndex == 0)
                {
                    for (int c = 0; c < reader.FieldCount; c++)
                    {
                        var header = Raw(reader, c);
                        if (header == null) continue;
                        var key = OnboardingSchema.Key(header);
                        if (sheet.Columns.Any(x => x.Key == key) && !columns.ContainsValue(key))
                        {
                            columns[c] = key;
                            layout.Columns.Add(key);
                        }
                        else layout.Unknown.Add(header);
                    }
                    continue;
                }
                var cells = new Dictionary<string, string>();
                foreach (var (c, key) in columns)
                {
                    var v = c < reader.FieldCount ? Raw(reader, c) : null;
                    if (v != null) cells[key] = v;
                }
                if (cells.Count == 0) continue;   // blank row
                if (staged.Rows.Count >= MaxRowsPerSheet)
                    return $"more than {MaxRowsPerSheet:N0} rows. Split the data or contact your platform team.";
                staged.Rows.Add(new OnbStagedRow(rowIndex + 1, cells));
            }
            layout.Rows = staged.Rows.Count;
            return null;
        }

        /// <summary>A cell as raw text, or null when blank.</summary>
        private static string? Raw(IExcelDataReader reader, int column)
        {
            if (column >= reader.FieldCount) return null;
            var error = reader.GetCellError(column);
            if (error != null) return ErrorPrefix + error;
            return reader.GetValue(column) switch
            {
                null or DBNull => null,
                DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                                                         : d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                double n => n.ToString("R", CultureInfo.InvariantCulture),
                bool b => b ? "TRUE" : "FALSE",
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                var o => NullIfBlank(Convert.ToString(o, CultureInfo.InvariantCulture))
            };
        }

        private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static string Title(string code) => OnboardingSchema.Workbook(code)?.Title ?? code;

        private static OnbReadResult Fail(OnbReadResult result, string message)
        {
            result.Fatal = message;
            result.Workbook = null;
            return result;
        }

        public static string ColumnName(int n) => n < 26 ? ((char)('A' + n)).ToString() : ColumnName(n / 26 - 1) + (char)('A' + n % 26);
    }
}
