using System.Globalization;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Writes an onboarding template (spec 37 §5.1): <c>Instructions</c>, the data sheets with a bold header row (and any
    /// pre-filled rows), <c>Lists</c> with the values of every drop-down, and a hidden <c>_template</c> sheet that the reader
    /// checks. List columns get a drop-down; a Code column gets one pointing at the key column of the sheet it refers to
    /// (Setup) or at the society's codes on <c>Lists</c> (later workbooks). No database.
    /// </summary>
    public static class OnboardingTemplateWriter
    {
        /// <summary>Rows that carry drop-downs; enough for any society's Setup and ledgers.</summary>
        const int ValidatedRows = 5000;

        public sealed record Context(string BrCode, string? SocietyName, DateTime Cutover, DateTime GeneratedAt);

        /// <param name="prefill">Rows to put on each data sheet (sheet id → rows of header → value). Settings sheets take
        /// setting name → value in one dictionary.</param>
        /// <param name="codeLists">For workbooks after Setup: the society's codes by referred sheet id (S2 → ledger codes …).</param>
        public static byte[] Write(OnbWorkbook workbook, Context context,
            IReadOnlyDictionary<string, List<Dictionary<string, object?>>>? prefill = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>>? codeLists = null)
        {
            prefill ??= new Dictionary<string, List<Dictionary<string, object?>>>();
            codeLists ??= new Dictionary<string, IReadOnlyList<string>>();
            var position = context.Cutover.Date.AddDays(-1);

            // ---- Lists: one column per distinct list, then the society's codes ----
            var lists = new List<(string Name, IReadOnlyList<string> Values)>();
            var listColumn = new Dictionary<string, string>();   // list signature → Lists!$X$2:$X$n
            string ListRange(string name, IReadOnlyList<string> values)
            {
                var signature = string.Join("|", values);
                if (listColumn.TryGetValue(signature, out var range)) return range;
                lists.Add((name, values));
                var col = ReportWorkbook.Column(lists.Count - 1);
                return listColumn[signature] = $"{OnboardingSchema.ListsSheet}!${col}$2:${col}${Math.Max(2, values.Count + 1)}";
            }

            string? Validation(OnbColumn col)
            {
                if (col.Type is OnbType.List or OnbType.YN)
                    return ListRange(col.Header, col.Type == OnbType.YN ? OnboardingSchema.YesNo : col.Values);
                if (col.Type != OnbType.Code || col.CodeOf == null) return null;
                var target = OnboardingSchema.SetupWorkbook.Sheet(col.CodeOf);
                if (target != null && workbook.Sheet(col.CodeOf) != null && target.KeyColumns.Length > 0)
                {
                    int keyIndex = target.Columns.ToList().FindIndex(c => c.Header == target.KeyColumns[0]);
                    var letter = ReportWorkbook.Column(keyIndex);
                    return $"'{target.TabName}'!${letter}$2:${letter}${ValidatedRows + 1}";
                }
                return codeLists.TryGetValue(col.CodeOf, out var codes) && codes.Count > 0
                    ? ListRange($"{target?.Title ?? col.CodeOf} codes", codes) : null;
            }

            var sheets = new List<ReportSheet> { Instructions(workbook, context, position) };
            foreach (var sheet in workbook.Sheets)
            {
                var rows = new List<SheetRow>();
                var validations = new List<SheetListValidation>();
                if (sheet.IsSettings)
                {
                    rows.Add(Header(["Setting", "Value", "Rule"]));
                    var values = prefill.TryGetValue(sheet.Id, out var p) && p.Count > 0 ? p[0] : new Dictionary<string, object?>();
                    int r = 2;
                    foreach (var setting in sheet.Settings)
                    {
                        rows.Add(new SheetRow([new SheetCell(setting.Header), Cell(values.GetValueOrDefault(setting.Header)),
                            new SheetCell($"{Need(setting.Need)} · {TypeText(setting)}{(string.IsNullOrEmpty(setting.Rule) ? "" : " · " + setting.Rule)}")]));
                        if (Validation(setting) is { } source) validations.Add(new SheetListValidation($"B{r}", source));
                        r++;
                    }
                    sheets.Add(new ReportSheet(sheet.TabName, [], [1.6, 1.4, 3.2], rows) { FrozenRows = 1, ListValidations = validations });
                    continue;
                }
                rows.Add(Header(sheet.Columns.Select(c => c.Header)));
                if (prefill.TryGetValue(sheet.Id, out var data))
                    foreach (var values in data)
                        rows.Add(new SheetRow(sheet.Columns.Select(c => Cell(values.GetValueOrDefault(c.Header))).ToList()));
                for (int i = 0; i < sheet.Columns.Count; i++)
                    if (Validation(sheet.Columns[i]) is { } source)
                    {
                        var letter = ReportWorkbook.Column(i);
                        validations.Add(new SheetListValidation($"{letter}2:{letter}{ValidatedRows + 1}", source));
                    }
                var widths = sheet.Columns.Select(c => Math.Max(c.Header.Length + 2, c.Type == OnbType.Text ? 18 : 12) / 15.0).ToArray();
                sheets.Add(new ReportSheet(sheet.TabName, [], widths, rows) { FrozenRows = 1, ListValidations = validations });
            }

            // ---- Lists and _template ----
            var listRows = new List<SheetRow> { Header(lists.Select(l => l.Name)) };
            int longest = lists.Count == 0 ? 0 : lists.Max(l => l.Values.Count);
            for (int i = 0; i < longest; i++)
                listRows.Add(new SheetRow(lists.Select(l => new SheetCell(i < l.Values.Count ? l.Values[i] : null)).ToList()));
            sheets.Add(new ReportSheet(OnboardingSchema.ListsSheet, [], lists.Select(l => Math.Max(l.Name.Length + 2, 14) / 15.0).DefaultIfEmpty(1).ToArray(), listRows));
            sheets.Add(new ReportSheet(OnboardingSchema.TemplateSheet, [], [1, 2],
            [
                new([new SheetCell("Workbook"), new SheetCell(workbook.Code)]),
                new([new SheetCell("Version"), new SheetCell(OnboardingSchema.TemplateVersion)]),
                new([new SheetCell("BrCode"), new SheetCell(context.BrCode)]),
                new([new SheetCell("Position Date"), new SheetCell(position.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture))]),
                new([new SheetCell("Generated At"), new SheetCell(context.GeneratedAt.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture))]),
            ]) { Hidden = true });
            return ReportWorkbook.Write(sheets);
        }

        static ReportSheet Instructions(OnbWorkbook workbook, Context context, DateTime position)
        {
            var rows = new List<SheetRow>
            {
                Line($"Society {context.SocietyName ?? context.BrCode} (code {context.BrCode})"),
                Line($"Cut-over date {context.Cutover:dd-MM-yyyy}: the first day you use the application."),
                Line($"Position date {position:dd-MM-yyyy}: every balance in this workbook is as at the end of this day."),
                Line(""),
                Line("How to fill in this workbook", bold: true),
                Line("• Keep row 1 of every data sheet as it is; enter data from row 2. Columns may be moved but not renamed."),
                Line("• M = mandatory, C = mandatory when its rule says so, O = optional."),
                Line("• Dates as dd-mm-yyyy. Amounts as plain positive numbers with at most 2 decimals: no ₹, commas or brackets."),
                Line("• Rates as a percentage per year, for example 9.5, unless the column says per month."),
                Line("• Do not merge cells, add total rows or leave formulas that show errors. Blank rows are ignored."),
                Line("• Keep every sheet, even one with nothing to enter. Do not change the hidden _template sheet."),
                Line(""),
            };
            foreach (var sheet in workbook.Sheets)
            {
                rows.Add(Line($"Sheet {sheet.TabName}" + (string.IsNullOrEmpty(sheet.Description) ? "" : $" — {sheet.Description}"), bold: true));
                rows.Add(Header([sheet.IsSettings ? "Setting" : "Column", "Type", "M/C/O", "Rule"]));
                foreach (var col in sheet.IsSettings ? sheet.Settings : sheet.Columns)
                    rows.Add(new SheetRow([new SheetCell(col.Header), new SheetCell(TypeText(col)), new SheetCell(Need(col.Need)),
                        new SheetCell(col.Rule)]));
                rows.Add(Line(""));
            }
            return new ReportSheet(OnboardingSchema.InstructionsSheet, [$"{workbook.Title} workbook (step {workbook.Step})"], [1.8, 2.2, 0.6, 5], rows);
        }

        static string TypeText(OnbColumn col) => col.Type switch
        {
            OnbType.Text => col.MaxLength > 0 ? $"Text, at most {col.MaxLength}" : "Text",
            OnbType.Date => "Date dd-mm-yyyy",
            OnbType.Amount => "Amount",
            OnbType.WholeRupees => "Whole rupees",
            OnbType.Rate => "Rate %",
            OnbType.Integer => "Whole number",
            OnbType.YN => "Y or N",
            OnbType.List => "One of: " + string.Join(", ", col.Values),
            OnbType.Code => col.CodeOf != null ? $"Code from {OnboardingSchema.SetupWorkbook.Sheet(col.CodeOf)?.TabName ?? col.CodeOf}" : "Code",
            _ => ""
        };

        static string Need(OnbNeed need) => need.ToString();

        static SheetRow Header(IEnumerable<string> headers) => new(headers.Select(h => new SheetCell(h)).ToList(), Header: true);

        static SheetRow Line(string text, bool bold = false) => new([new SheetCell(text.Length == 0 ? null : text)], Emphasis: bold);

        static SheetCell Cell(object? value) => value switch
        {
            null => new SheetCell(null),
            DateTime d => new SheetCell(d, NumberFormat: "d"),
            double d => new SheetCell(d, NumberFormat: Math.Abs(d - Math.Round(d)) < 1e-9 ? "0" : "0.00"),
            bool b => new SheetCell(b ? "Y" : "N"),
            _ => new SheetCell(value)
        };
    }
}
