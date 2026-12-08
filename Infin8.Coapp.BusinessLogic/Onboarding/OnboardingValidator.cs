using System.Globalization;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>One issue (spec 37 §12, §14). Severity 'E' blocks; 'W' must be acknowledged before commit. Row null = the sheet.</summary>
    public sealed record OnbIssueItem(string Workbook, string? Sheet, int? ExcelRow, string? Column, string? Value,
        char Severity, string Code, string Message, string? HowToFix);

    /// <summary>A data row after pass 1: typed values by column key (Text/List/Code/YN string, Date DateTime, Amount/Rate double,
    /// Integer/WholeRupees long). <see cref="Ok"/> is false when pass 1 found an error on it; pass 2 then leaves it alone.</summary>
    public sealed class OnbParsedRow
    {
        public required string Sheet { get; init; }
        public required int ExcelRow { get; init; }
        public Dictionary<string, object?> Values { get; } = new();
        public bool Ok { get; set; } = true;

        public object? Get(string header) => Values.TryGetValue(OnboardingSchema.Key(header), out var v) ? v : null;
        public string? Text(string header) => Get(header) as string;
        public string? CodeUpper(string header) => (Get(header) as string)?.Trim().ToUpperInvariant();
        public double Number(string header) => Get(header) switch { double d => d, long l => l, _ => 0 };
        public bool Has(string header) => Get(header) != null;
        public DateTime? Date(string header) => Get(header) as DateTime?;
    }

    /// <summary>A ledger of S2 as the later sheets see it.</summary>
    public sealed record OnbLedger(string Code, string Name, string? GroupCode, OnbLedgerClass Class, string? Role, int ExcelRow);

    public sealed class OnbValidationResult
    {
        public List<OnbIssueItem> Issues { get; } = [];
        public Dictionary<string, List<OnbParsedRow>> Rows { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>S2 ledgers by upper-case code, in sheet order. Empty when Setup is not staged.</summary>
        public Dictionary<string, OnbLedger> Ledgers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int Errors(string workbook) => Issues.Count(i => i.Workbook == workbook && i.Severity == 'E');
        public int Warnings(string workbook) => Issues.Count(i => i.Workbook == workbook && i.Severity == 'W');
    }

    /// <summary>
    /// Spec 37 §12: validation of the staged workbooks, re-run in full after every upload (a new Setup re-checks Ledger
    /// openings). Pass 1 checks each sheet and row on its own; pass 2 the rules across rows and sheets of §6 and §7, on rows
    /// that passed pass 1 only; R14 is the trial-balance tally. Issue codes are ONB-&lt;sheet&gt;-nnn: 001–012 are the same
    /// for every sheet, 020 onwards are the sheet's own rules, 030–031 references, 040 a ledger controlling two kinds.
    /// No database.
    /// </summary>
    public sealed class OnboardingValidator
    {
        static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

        readonly DateTime _cutover, _position;
        readonly OnbValidationResult _result = new();
        readonly Dictionary<string, OnbStagedWorkbook> _staged;
        // Settings sheets: setting key → (excel row, typed value).
        readonly Dictionary<string, Dictionary<string, (int Row, object? Value)>> _settings = new(StringComparer.OrdinalIgnoreCase);
        // Ledger code → every use that makes it a control ledger.
        readonly Dictionary<string, List<(string Kind, string Where)>> _controls = new(StringComparer.OrdinalIgnoreCase);

        OnboardingValidator(DateTime cutover, IEnumerable<OnbStagedWorkbook> workbooks)
        {
            _cutover = cutover.Date;
            _position = cutover.Date.AddDays(-1);
            _staged = workbooks.ToDictionary(w => w.Code, StringComparer.OrdinalIgnoreCase);
        }

        public static OnbValidationResult Validate(DateTime cutover, IEnumerable<OnbStagedWorkbook> workbooks)
        {
            var v = new OnboardingValidator(cutover, workbooks);
            v.Run();
            return v._result;
        }

        void Run()
        {
            foreach (var wb in OnboardingSchema.Workbooks)
                if (_staged.TryGetValue(wb.Code, out var staged))
                    foreach (var sheet in wb.Sheets) PassOne(wb, sheet, staged);

            if (_staged.ContainsKey(OnboardingSchema.Setup))
            {
                BuildLedgers();
                References(OnboardingSchema.SetupWorkbook);
                S2Rules(); S4Rules(); S5Rules(); S6Rules(); S7Rules(); S8Rules(); S10Rules(); S11Rules();
                ControlConflicts();
            }
            // Ledger openings are checked against Setup; without a staged Setup only pass 1 applies.
            if (_staged.ContainsKey(OnboardingSchema.Ledgers) && _staged.ContainsKey(OnboardingSchema.Setup))
            {
                References(OnboardingSchema.LedgersWorkbook);
                B1Rules();
            }
        }

        // ================================================================ pass 1

        void PassOne(OnbWorkbook wb, OnbSheet sheet, OnbStagedWorkbook staged)
        {
            var rows = _result.Rows[sheet.Id] = [];
            if (!staged.Sheets.TryGetValue(sheet.Id, out var data))
            {
                Error(wb, sheet, null, null, null, "001", $"Sheet {sheet.TabName} is missing.",
                    "Download the template again; keep every sheet even when it has no rows.");
                return;
            }
            var present = data.Layout.Columns.ToHashSet();
            foreach (var col in sheet.Columns.Where(c => c.Need == OnbNeed.M && !present.Contains(c.Key)))
                Error(wb, sheet, null, col.Header, null, "002", $"Column {col.Header} is missing.", "Put the column back with its header in row 1.");
            foreach (var header in data.Layout.Unknown)
                Warn(wb, sheet, null, header, null, "003", $"Column {header} is not recognised and was ignored.",
                    "Check the header against the Instructions sheet, or delete the column.");
            foreach (var range in data.Layout.Merged)
                Error(wb, sheet, null, null, range, "004", $"Cells {range} are merged.", "Unmerge the cells and fill in each one.");

            if (sheet.IsSettings) { SettingsPassOne(wb, sheet, data); return; }

            foreach (var raw in data.Rows)
            {
                var row = new OnbParsedRow { Sheet = sheet.Id, ExcelRow = raw.ExcelRow };
                rows.Add(row);
                if (raw.Cells.Values.Any(v => v.Trim().StartsWith("total", StringComparison.OrdinalIgnoreCase)))
                {
                    row.Ok = false;
                    Error(wb, sheet, raw.ExcelRow, null, null, "005", $"Row {raw.ExcelRow} looks like a total.",
                        "Delete total rows; the tally does the adding.");
                    continue;
                }
                foreach (var col in sheet.Columns)
                {
                    var text = raw.Cells.GetValueOrDefault(col.Key);
                    if (text == null)
                    {
                        if (col.Need == OnbNeed.M && present.Contains(col.Key))
                        {
                            row.Ok = false;
                            Error(wb, sheet, raw.ExcelRow, col.Header, null, "006", $"Row {raw.ExcelRow}: {col.Header} is blank.", "Fill it in.");
                        }
                        continue;
                    }
                    if (OnboardingValueParser.TryParse(col, text, _position, out var value, out var error)) row.Values[col.Key] = value;
                    else
                    {
                        row.Ok = false;
                        Error(wb, sheet, raw.ExcelRow, col.Header, text, "007", $"Row {raw.ExcelRow}: {col.Header} {error}", RuleHint(col));
                    }
                }
            }
            Duplicates(wb, sheet, rows, sheet.KeyColumns, "011");
            foreach (var unique in sheet.UniqueColumns) Duplicates(wb, sheet, rows, [unique], "012");
        }

        void SettingsPassOne(OnbWorkbook wb, OnbSheet sheet, OnbStagedSheet data)
        {
            var found = _settings[sheet.Id] = new(StringComparer.OrdinalIgnoreCase);
            var firstRow = new Dictionary<string, int>();
            foreach (var raw in data.Rows)
            {
                var name = raw["Setting"];
                var text = raw["Value"];
                if (name == null)
                {
                    Error(wb, sheet, raw.ExcelRow, "Setting", null, "006", $"Row {raw.ExcelRow}: Setting is blank.", "Fill it in or delete the row.");
                    continue;
                }
                var setting = sheet.Setting(name);
                if (setting == null)
                {
                    Warn(wb, sheet, raw.ExcelRow, "Setting", name, "008", $"Row {raw.ExcelRow}: setting '{name}' is not recognised and was ignored.",
                        "Use the setting names on the Instructions sheet.");
                    continue;
                }
                if (firstRow.TryGetValue(setting.Key, out var earlier))
                {
                    Error(wb, sheet, raw.ExcelRow, "Setting", name, "009", $"Row {raw.ExcelRow}: {setting.Header} is already given on row {earlier}.",
                        "Keep one row per setting.");
                    continue;
                }
                firstRow[setting.Key] = raw.ExcelRow;
                if (text == null)
                {
                    if (setting.Need == OnbNeed.M)
                        Error(wb, sheet, raw.ExcelRow, setting.Header, null, "006", $"Row {raw.ExcelRow}: {setting.Header} has no value.", "Fill in the Value column.");
                    found[setting.Key] = (raw.ExcelRow, null);
                    continue;
                }
                if (OnboardingValueParser.TryParse(setting, text, _position, out var value, out var error))
                    found[setting.Key] = (raw.ExcelRow, value);
                else
                {
                    found[setting.Key] = (raw.ExcelRow, null);
                    Error(wb, sheet, raw.ExcelRow, setting.Header, text, "007", $"Row {raw.ExcelRow}: {setting.Header} {error}", RuleHint(setting));
                }
            }
            foreach (var missing in sheet.Settings.Where(s => s.Need == OnbNeed.M && !firstRow.ContainsKey(s.Key)))
                Error(wb, sheet, null, missing.Header, null, "010", $"Setting {missing.Header} is missing.", "Add a row for it.");
        }

        void Duplicates(OnbWorkbook wb, OnbSheet sheet, List<OnbParsedRow> rows, string[] columns, string code)
        {
            if (columns.Length == 0) return;
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var parts = columns.Select(c => Display(row.Get(c))).ToArray();
                if (parts.Any(p => p.Length == 0)) continue;
                var key = string.Join(" / ", parts);
                if (seen.TryGetValue(key, out var first))
                {
                    row.Ok = false;
                    Error(wb, sheet, row.ExcelRow, string.Join(", ", columns), key, code,
                        $"Row {row.ExcelRow}: {string.Join(" and ", columns)} {key} already appears on row {first}.", "Keep one row for it.");
                }
                else seen[key] = row.ExcelRow;
            }
        }

        // ================================================================ pass 2: references and ledgers

        IEnumerable<OnbParsedRow> Ok(string sheetId) =>
            _result.Rows.TryGetValue(sheetId, out var rows) ? rows.Where(r => r.Ok) : [];

        /// <summary>Codes a sheet defines: its first key column, from every row that has one (not only rows that passed),
        /// so one bad cell does not turn every reference to its row into a second error.</summary>
        HashSet<string> CodesOf(string sheetId)
        {
            var sheet = OnboardingSchema.SetupWorkbook.Sheet(sheetId);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (sheet == null || sheet.KeyColumns.Length == 0 || !_staged.TryGetValue(OnboardingSchema.Setup, out var setup)
                || !setup.Sheets.TryGetValue(sheetId, out var data)) return set;
            foreach (var row in data.Rows)
                if (row[sheet.KeyColumns[0]] is { } code) set.Add(code.Trim());
            return set;
        }

        void BuildLedgers()
        {
            var groups = new Dictionary<string, OnbLedgerClass>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in Ok("S1"))
                if (g.Text("Group Code") is { } code && g.Text("Class") is { } cls)
                    groups[code.Trim()] = (OnbLedgerClass)(Array.IndexOf(OnboardingSchema.Classes, cls) + 1);
            if (!_staged[OnboardingSchema.Setup].Sheets.TryGetValue("S2", out var s2)) return;
            foreach (var raw in s2.Rows)
            {
                var code = raw["Ledger Code"]?.Trim();
                if (code == null || _result.Ledgers.ContainsKey(code)) continue;
                var group = raw["Group Code"]?.Trim();
                var role = raw["Ledger Role"] is { } r ? OnboardingValueParser.MatchList(r, OnboardingSchema.LedgerRoles) : null;
                _result.Ledgers[code] = new OnbLedger(code, raw["Ledger Name"]?.Trim() ?? "", group,
                    group != null && groups.TryGetValue(group, out var c) ? c : OnbLedgerClass.None, role, raw.ExcelRow);
            }
        }

        void References(OnbWorkbook wb)
        {
            var codes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> Codes(string id) => codes.TryGetValue(id, out var s) ? s : codes[id] = CodesOf(id);

            foreach (var sheet in wb.Sheets)
            {
                if (sheet.IsSettings)
                {
                    if (!_settings.TryGetValue(sheet.Id, out var values)) continue;
                    foreach (var setting in sheet.Settings.Where(s => s.CodeOf != null))
                        if (values.TryGetValue(setting.Key, out var v) && v.Value is string code)
                            Reference(wb, sheet, v.Row, setting, code, Codes(setting.CodeOf!));
                    continue;
                }
                foreach (var row in Ok(sheet.Id))
                    foreach (var col in sheet.Columns.Where(c => c.CodeOf != null))
                        if (row.Text(col.Header) is { } code && !Reference(wb, sheet, row.ExcelRow, col, code, Codes(col.CodeOf!)))
                            row.Ok = false;
            }
        }

        bool Reference(OnbWorkbook wb, OnbSheet sheet, int row, OnbColumn col, string code, HashSet<string> codes)
        {
            code = code.Trim();
            var target = OnboardingSchema.SetupWorkbook.Sheet(col.CodeOf!)!;
            if (!codes.Contains(code))
            {
                Error(wb, sheet, row, col.Header, code, "030", $"Row {row}: {col.Header} {code} is not in sheet {target.TabName}.",
                    $"Use a code from sheet {target.TabName}, or add it there.");
                return false;
            }
            if (col.CodeOf != "S2" || !_result.Ledgers.TryGetValue(code, out var ledger)) return true;
            if (col.Class != OnbLedgerClass.None && ledger.Class != OnbLedgerClass.None && ledger.Class != col.Class)
            {
                Error(wb, sheet, row, col.Header, code, "031",
                    $"Row {row}: {col.Header} {code} ({ledger.Name}) is {A(ledger.Class)} ledger; it must be {col.Class}.",
                    $"Choose a {col.Class} ledger, or correct the ledger's group in S2.");
                return false;
            }
            if (col.Control != null) AddControl(code, col.Control, $"{sheet.Id} row {row}, {col.Header}");
            return true;
        }

        void AddControl(string ledger, string kind, string where)
        {
            if (!_controls.TryGetValue(ledger, out var list)) _controls[ledger] = list = [];
            list.Add((kind, where));
        }

        void ControlConflicts()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            foreach (var (code, uses) in _controls)
            {
                var kinds = uses.GroupBy(u => u.Kind).ToList();
                if (kinds.Count < 2) continue;
                var a = kinds[0].First();
                var b = kinds[1].First();
                _result.Ledgers.TryGetValue(code, out var ledger);
                Error(wb, OnboardingSchema.S2, ledger?.ExcelRow, "Ledger Code", code, "040",
                    $"Ledger {code}{(ledger == null ? "" : $" ({ledger.Name})")} is used as {Kind(a.Kind)} ({a.Where}) and as {Kind(b.Kind)} ({b.Where}). " +
                    "A ledger can control one kind of balance only.",
                    "Give each kind of balance its own ledger.");
            }
        }

        static string Kind(string kind) => kind.ToLowerInvariant().Replace('_', ' ');

        // ================================================================ pass 2: Setup rules

        void S2Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S2;
            var rows = Ok("S2").ToList();
            foreach (var (role, code) in new[] { ("CASH", "020"), ("SHARE_CAPITAL", "021"), ("DIVIDEND_PAYABLE", "022") })
            {
                var withRole = rows.Where(r => r.Text("Ledger Role") == role).ToList();
                if (withRole.Count == 0 && _result.Ledgers.Values.All(l => l.Role != role))
                    Error(wb, sheet, null, "Ledger Role", role, code, $"No ledger has the role {role}; exactly one must.", $"Set Ledger Role {role} on that ledger.");
                foreach (var extra in withRole.Skip(1))
                    Error(wb, sheet, extra.ExcelRow, "Ledger Role", role, code,
                        $"Row {extra.ExcelRow}: {role} is already the role of row {withRole[0].ExcelRow}; exactly one ledger may have it.", "Clear the role on one of them.");
            }
            foreach (var row in rows)
            {
                var code = row.Text("Ledger Code")!.Trim();
                var role = row.Text("Ledger Role");
                _result.Ledgers.TryGetValue(code, out var ledger);
                if (role != null)
                {
                    var need = role is "CASH" or "BANK" or "MEMBER_SUSPENSE_RECEIVABLE" or "STAFF_SUSPENSE_RECEIVABLE"
                        ? OnbLedgerClass.Assets : OnbLedgerClass.Liabilities;
                    if (ledger != null && ledger.Class != OnbLedgerClass.None && ledger.Class != need)
                        Error(wb, sheet, row.ExcelRow, "Ledger Role", role, "023",
                            $"Row {row.ExcelRow}: a {role} ledger must be in {A(need)} group; {code} is in {A(ledger.Class)} group.", "Correct the group or the role.");
                    AddControl(code, role switch
                    {
                        "CASH" => OnboardingSchema.CtlCash,
                        "BANK" => OnboardingSchema.CtlBank,
                        "SHARE_CAPITAL" => OnboardingSchema.CtlShare,
                        "DIVIDEND_PAYABLE" => OnboardingSchema.CtlDividend,
                        "MEMBER_SUSPENSE_RECEIVABLE" or "MEMBER_SUSPENSE_PAYABLE" => OnboardingSchema.CtlMemberSuspense,
                        _ => OnboardingSchema.CtlStaffSuspense
                    }, $"S2 row {row.ExcelRow}, role {role}");
                }
                if (role == "BANK" && !row.Has("Bank Account No"))
                    Error(wb, sheet, row.ExcelRow, "Bank Account No", null, "024", $"Row {row.ExcelRow}: a BANK ledger needs its Bank Account No.", "Fill in the account number.");
                bool suspense = role != null && role.Contains("SUSPENSE");
                if (row.Has("Interest on Balance") && !suspense)
                    Error(wb, sheet, row.ExcelRow, "Interest on Balance", row.Text("Interest on Balance"), "025",
                        $"Row {row.ExcelRow}: Interest on Balance applies to suspense ledgers only.", "Clear it, or give the ledger a suspense role.");
                if (row.Text("Interest on Balance") == "Y" && !row.Has("Interest Ledger Code"))
                    Error(wb, sheet, row.ExcelRow, "Interest Ledger Code", null, "026",
                        $"Row {row.ExcelRow}: Interest on Balance is Y, so the Interest Ledger Code is needed.", "Fill in the ledger that the interest goes to.");
                if ((role == "BANK" || suspense) && (row.Text("Ledger Name")?.Length ?? 0) > 50)
                    Error(wb, sheet, row.ExcelRow, "Ledger Name", row.Text("Ledger Name"), "027",
                        $"Row {row.ExcelRow}: the name of a {role} ledger can be at most 50 characters.", "Shorten the name.");
            }
        }

        void S4Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S4;
            var rows = Ok("S4").ToList();
            var thrift = rows.Where(r => r.Text("Kind") == "THRIFT").ToList();
            if (thrift.Count == 0 && _result.Rows["S4"].All(r => r.Text("Kind") != "THRIFT"))
                Error(wb, sheet, null, "Kind", "THRIFT", "020", "No deposit type is THRIFT; exactly one must be.", "Set Kind THRIFT on the thrift deposit.");
            foreach (var extra in thrift.Skip(1))
                Error(wb, sheet, extra.ExcelRow, "Kind", "THRIFT", "020", $"Row {extra.ExcelRow}: row {thrift[0].ExcelRow} is already THRIFT; exactly one may be.", "Set Kind OTHER on one of them.");
            var fw = rows.Where(r => r.Text("Kind") == "FAMILY_WELFARE").ToList();
            foreach (var extra in fw.Skip(1))
                Error(wb, sheet, extra.ExcelRow, "Kind", "FAMILY_WELFARE", "021", $"Row {extra.ExcelRow}: row {fw[0].ExcelRow} is already FAMILY_WELFARE; at most one may be.", "Set Kind OTHER on one of them.");
            foreach (var row in rows)
            {
                int r = row.ExcelRow;
                if (row.Number("Interest Rate") > 0 && !row.Has("Interest Ledger"))
                    Error(wb, sheet, r, "Interest Ledger", null, "022", $"Row {r}: the Interest Rate is above 0, so the Interest Ledger is needed.", "Fill in the Expenditure ledger the interest is charged to.");
                if (row.Text("Demand Basis") == "FIXED" && !row.Has("Fixed Amount"))
                    Error(wb, sheet, r, "Fixed Amount", null, "023", $"Row {r}: Demand Basis FIXED needs the Fixed Amount.", "Fill in the monthly amount.");
                if (row.Text("Demand Basis") == "PERCENT_OF_BASIC" && !row.Has("Percent of Basic"))
                    Error(wb, sheet, r, "Percent of Basic", null, "024", $"Row {r}: Demand Basis PERCENT_OF_BASIC needs the Percent of Basic.", "Fill in the percentage.");
                var month = row.Get("Demand Month") as long?;
                if (row.Text("Frequency") == "ANNUAL" && month == null)
                    Error(wb, sheet, r, "Demand Month", null, "025", $"Row {r}: an ANNUAL deposit needs its Demand Month (1 to 12).", "Fill in the month number.");
                if (month is < 1 or > 12)
                    Error(wb, sheet, r, "Demand Month", month.ToString(), "025", $"Row {r}: Demand Month {month} is not 1 to 12.", "Enter the month number.");
                var portion = row.Number("Portion to Other Ledger %");
                if (portion > 100)
                    Error(wb, sheet, r, "Portion to Other Ledger %", Display(portion), "026", $"Row {r}: the portion to the other ledger cannot be above 100%.", "Correct the percentage.");
                if (portion > 0 && !row.Has("Other Ledger"))
                    Error(wb, sheet, r, "Other Ledger", null, "027", $"Row {r}: part of the deposit goes to another ledger, so Other Ledger is needed.", "Fill in the ledger.");
                if (row.Date("Rate With Effect From") is { } wef && wef > _cutover)
                    Error(wb, sheet, r, "Rate With Effect From", $"{wef:dd-MM-yyyy}", "028",
                        $"Row {r}: the rate takes effect on {wef:dd-MM-yyyy}, after the cut-over date {_cutover:dd-MM-yyyy}; the deposit would have no rate on the first day.",
                        "Give the rate in force on the cut-over date.");
            }
        }

        void S5Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S5;
            var rows = Ok("S5").ToList();
            var rd = rows.Where(r => r.Text("Category") == "RD_LOAN").ToList();
            foreach (var extra in rd.Skip(1))
                Error(wb, sheet, extra.ExcelRow, "Category", "RD_LOAN", "020", $"Row {extra.ExcelRow}: row {rd[0].ExcelRow} is already the RD_LOAN scheme; at most one may be.", "Keep one RD loan scheme.");
            var fd = rows.Where(r => r.Text("Category") == "FD_LOAN").ToList();
            foreach (var extra in fd.Skip(1))
                Warn(wb, sheet, extra.ExcelRow, "Category", "FD_LOAN", "021",
                    $"Row {extra.ExcelRow}: there is more than one FD_LOAN scheme; a new loan on FD always uses the first (row {fd[0].ExcelRow}).", "Keep one FD loan scheme if you can.");
            foreach (var row in rows)
            {
                int r = row.ExcelRow;
                if (row.Text("Category") is "FD_LOAN" or "RD_LOAN" && row.Text("Repayment") != "BULLET")
                    Error(wb, sheet, r, "Repayment", row.Text("Repayment"), "022", $"Row {r}: a loan on FD or RD is repaid in one sum; Repayment must be BULLET.", "Set Repayment BULLET.");
                if (row.Has("Interest Receivable Ledger") && !row.Has("Interest Receivable Reserve Ledger"))
                    Error(wb, sheet, r, "Interest Receivable Reserve Ledger", null, "023",
                        $"Row {r}: an Interest Receivable Ledger needs its Interest Receivable Reserve Ledger.", "Fill in the overdue interest reserve ledger, or clear both.");
            }
        }

        void S6Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var rates = Ok("S6").ToList();
            foreach (var scheme in Ok("S5"))
            {
                var code = scheme.Text("Scheme Code")!.Trim();
                if (!rates.Any(r => string.Equals(r.Text("Scheme Code")?.Trim(), code, StringComparison.OrdinalIgnoreCase) && r.Date("With Effect From") <= _cutover))
                    Error(wb, OnboardingSchema.S6, null, "Scheme Code", code, "020",
                        $"Loan scheme {code} has no interest rate dated on or before the cut-over date {_cutover:dd-MM-yyyy}.", "Add the rate in force on that day.");
            }
        }

        void S7Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S7;
            var rows = Ok("S7").ToList();
            var security = rows.Where(r => r.Text("Type") == "SECURITY_DEPOSIT").ToList();
            foreach (var extra in security.Skip(1))
                Error(wb, sheet, extra.ExcelRow, "Type", "SECURITY_DEPOSIT", "020",
                    $"Row {extra.ExcelRow}: row {security[0].ExcelRow} is already the SECURITY_DEPOSIT scheme; at most one may be.", "Keep one security deposit scheme.");
            foreach (var row in rows)
            {
                int r = row.ExcelRow;
                if (row.Number("Maximum Period") < row.Number("Minimum Period"))
                    Error(wb, sheet, r, "Maximum Period", Display(row.Get("Maximum Period")), "021", $"Row {r}: the Maximum Period is less than the Minimum Period.", "Correct the periods.");
                if (row.Text("Type") == "RD" && !row.Has("Penal Ledger"))
                    Error(wb, sheet, r, "Penal Ledger", null, "022", $"Row {r}: an RD scheme needs its Penal Ledger.", "Fill in the Income ledger for late-instalment penal.");
            }
        }

        void S8Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S8;
            var schemeType = Ok("S7").ToDictionary(r => r.Text("Scheme Code")!.Trim(), r => r.Text("Type"), StringComparer.OrdinalIgnoreCase);
            var rows = Ok("S8").ToList();
            foreach (var row in rows)
            {
                int r = row.ExcelRow;
                if (row.Number("Period To") < row.Number("Period From"))
                    Error(wb, sheet, r, "Period To", Display(row.Get("Period To")), "020", $"Row {r}: Period To is less than Period From.", "Correct the band.");
                if (schemeType.GetValueOrDefault(row.Text("Scheme Code")!.Trim()) == "RD" && !row.Has("RD Penal Rate (% per month)"))
                    Error(wb, sheet, r, "RD Penal Rate (% per month)", null, "022", $"Row {r}: an RD rate band needs the RD Penal Rate (% per month).", "Fill in the monthly penal rate.");
            }
            foreach (var band in rows.GroupBy(r => (Scheme: r.CodeUpper("Scheme Code"), Wef: r.Date("With Effect From"), Unit: r.Text("Period Unit"))))
            {
                var ordered = band.OrderBy(r => r.Number("Period From")).ToList();
                for (int i = 1; i < ordered.Count; i++)
                    if (ordered[i].Number("Period From") <= ordered[i - 1].Number("Period To"))
                        Error(wb, sheet, ordered[i].ExcelRow, "Period From", Display(ordered[i].Get("Period From")), "021",
                            $"Row {ordered[i].ExcelRow}: the band overlaps row {ordered[i - 1].ExcelRow} (scheme {band.Key.Scheme}, {band.Key.Wef:dd-MM-yyyy}, {band.Key.Unit}).",
                            "Make the bands of one scheme and date follow each other without overlapping.");
            }
            foreach (var (code, _) in schemeType)
                if (!rows.Any(r => string.Equals(r.Text("Scheme Code")?.Trim(), code, StringComparison.OrdinalIgnoreCase) && r.Date("With Effect From") <= _cutover))
                    Warn(wb, sheet, null, "Scheme Code", code, "023",
                        $"Scheme {code} has no interest rate dated on or before the cut-over date {_cutover:dd-MM-yyyy}.", "Add the rates in force on that day, unless the scheme pays no interest.");
        }

        void S10Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            if (_settings.TryGetValue("S10a", out var settings))
            {
                var sheet = OnboardingSchema.S10a;
                if (Setting(settings, "Retirement Age (years)") is (var r1, long age) && age is < 18 or > 80)
                    Error(wb, sheet, r1, "Value", age.ToString(), "020", $"Row {r1}: a retirement age of {age} is not 18 to 80.", "Enter the age in years.");
                if (Setting(settings, "Share Face Value") is (var r2, double face) && face <= 0)
                    Error(wb, sheet, r2, "Value", Display(face), "021", $"Row {r2}: the Share Face Value must be above 0.", "Enter the value of one share.");
                if (Setting(settings, "Excess Recovery Ledger") is (var r3, string ledger)
                    && _result.Ledgers.TryGetValue(ledger.Trim(), out var l) && l.Role != "MEMBER_SUSPENSE_PAYABLE")
                    Error(wb, sheet, r3, "Value", ledger, "022",
                        $"Row {r3}: the Excess Recovery Ledger {ledger} must have the role MEMBER_SUSPENSE_PAYABLE in S2.", "Choose a member suspense payable ledger.");
                if (Setting(settings, "Last Salary Month Paid") is (var r4, string month)
                    && !DateTime.TryParseExact(month, ["MMM-yyyy", "MMM yyyy", "MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    Error(wb, sheet, r4, "Value", month, "023", $"Row {r4}: '{month}' is not a month like Mar-2026.", "Enter the month as mmm-yyyy.");
            }

            var priorities = Ok("S10b").ToList();
            var numbers = priorities.Select(p => p.Get("Priority No") as long?).Where(n => n != null).Select(n => n!.Value).OrderBy(n => n).ToList();
            for (int i = 0; i < numbers.Count; i++)
                if (numbers[i] != i + 1)
                {
                    Error(wb, OnboardingSchema.S10b, null, "Priority No", numbers[i].ToString(), "020",
                        $"Priority numbers must run 1, 2, 3 … without gaps; {i + 1} is missing.", "Renumber the rows.");
                    break;
                }
            var schemes = CodesOf("S5");
            var deposits = CodesOf("S4");
            foreach (var p in priorities)
            {
                int r = p.ExcelRow;
                var head = p.Text("Head")!;
                var code = p.Text("Scheme or Deposit Code")?.Trim();
                bool loan = OnboardingSchema.LoanHeads.Contains(head), deposit = OnboardingSchema.DepositHeads.Contains(head);
                if ((loan || deposit) && code == null)
                    Error(wb, OnboardingSchema.S10b, r, "Scheme or Deposit Code", null, "023",
                        $"Row {r}: head {head} needs {(loan ? "a Scheme Code (S5)" : "a Deposit Code (S4)")}.", "Fill in the code.");
                else if (loan && !schemes.Contains(code!))
                    Error(wb, OnboardingSchema.S10b, r, "Scheme or Deposit Code", code, "021", $"Row {r}: {code} is not a Scheme Code in S5.", "Use a code from S5.");
                else if (deposit && !deposits.Contains(code!))
                    Error(wb, OnboardingSchema.S10b, r, "Scheme or Deposit Code", code, "022", $"Row {r}: {code} is not a Deposit Code in S4.", "Use a code from S4.");
                else if (!loan && !deposit && code != null)
                    Warn(wb, OnboardingSchema.S10b, r, "Scheme or Deposit Code", code, "024", $"Row {r}: head {head} takes no code; {code} is ignored.", "Clear the code.");
            }
        }

        void S11Rules()
        {
            var wb = OnboardingSchema.SetupWorkbook;
            var sheet = OnboardingSchema.S11a;
            var components = CodesOf("S11a");
            foreach (var row in Ok("S11a"))
            {
                int r = row.ExcelRow;
                var basis = row.Text("Basis")?.Trim();
                if (row.Text("Method") == "PERCENTAGE" && basis == null)
                    // A warning, not the spec's error: live payroll carries calculation_basis but does not compute from it, and
                    // the template society's own percentage components have none.
                    Warn(wb, sheet, r, "Basis", null, "020", $"Row {r}: a PERCENTAGE component has no Basis (the component it is a percentage of).", "Fill in the Component Code, for example BP.");
                else if (basis != null && (!components.Contains(basis) || string.Equals(basis, row.Text("Component Code")?.Trim(), StringComparison.OrdinalIgnoreCase)))
                    Error(wb, sheet, r, "Basis", basis, "021", $"Row {r}: Basis {basis} is not another Component Code in this sheet.", "Use the code of another component.");
            }
        }

        // ================================================================ pass 2: Ledger openings (B1) and R14

        void B1Rules()
        {
            var wb = OnboardingSchema.LedgersWorkbook;
            var sheet = OnboardingSchema.B1;
            var rows = Ok("B1").ToList();
            var tallied = _controls.Where(c => c.Value.Any(u => OnboardingSchema.TalliedControls.Contains(u.Kind)))
                .Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            decimal debit = 0, credit = 0;
            bool aprilFirst = _cutover.Month == 4 && _cutover.Day == 1;

            foreach (var row in rows)
            {
                int r = row.ExcelRow;
                var code = row.Text("Ledger Code")!.Trim();
                given.Add(code);
                decimal dr = (decimal)row.Number("Debit"), cr = (decimal)row.Number("Credit");
                debit += dr;
                credit += cr;
                if (!_result.Ledgers.TryGetValue(code, out var ledger)) continue;   // reported by References
                if (row.Text("Ledger Name") is { } name && !string.Equals(name.Trim(), ledger.Name, StringComparison.OrdinalIgnoreCase))
                    Error(wb, sheet, r, "Ledger Name", name, "020",
                        $"Row {r}: ledger {code} is named '{ledger.Name}' in Setup, not '{name.Trim()}'. The rows may have been sorted out of line.", "Check the row; correct the code or the name.");
                if (dr > 0 && cr > 0)
                {
                    Error(wb, sheet, r, "Debit", null, "021", $"Row {r}: ledger {code} has both a debit and a credit.", "Enter the net balance on one side only.");
                    continue;
                }
                if (dr == 0 && cr == 0) continue;
                if (aprilFirst && ledger.Class is OnbLedgerClass.Income or OnbLedgerClass.Expenditure)
                    Error(wb, sheet, r, dr > 0 ? "Debit" : "Credit", Money(dr + cr), "024",
                        $"Row {r}: {ledger.Class} ledger {code} has a balance, but the cut-over is on 1 April; income and expenditure start the year at nil.",
                        "Close the previous year's income and expenditure into the reserves, then enter nil here.");
                if (ledger.Role == "CASH" && cr > 0)
                    Error(wb, sheet, r, "Credit", Money(cr), "025", $"Row {r}: the cash ledger {code} cannot have a credit balance.", "Check the cash balance.");
                else if (ledger.Role == "BANK" && cr > 0)
                    Warn(wb, sheet, r, "Credit", Money(cr), "026", $"Row {r}: bank ledger {code} has a credit balance (an overdraft).", "Acknowledge it if the account is overdrawn.");
                else if (ledger.Class != OnbLedgerClass.None)
                {
                    bool debitSide = ledger.Class is OnbLedgerClass.Assets or OnbLedgerClass.Expenditure;
                    if (debitSide ? cr > 0 : dr > 0)
                    {
                        var side = debitSide ? "credit" : "debit";
                        if (tallied.Contains(code))
                            Error(wb, sheet, r, debitSide ? "Credit" : "Debit", Money(dr + cr), "027",
                                $"Row {r}: {ledger.Class} ledger {code} ({ledger.Name}) has a {side} balance. It controls member or staff balances, which cannot be negative.",
                                "Check the balance and the side.");
                        else
                            Warn(wb, sheet, r, debitSide ? "Credit" : "Debit", Money(dr + cr), "028",
                                $"Row {r}: {ledger.Class} ledger {code} ({ledger.Name}) has a {side} balance, the opposite of its usual side.", "Acknowledge it if it is right.");
                    }
                }
            }
            var all = _result.Rows["B1"];
            if (all.Count == 0)
            {
                if (_staged[OnboardingSchema.Ledgers].Sheets.ContainsKey("B1"))
                    Error(wb, sheet, null, null, null, "022", "The trial balance has no rows.", "Enter every ledger of Setup with its balance (0 if none).");
                return;
            }
            foreach (var ledger in _result.Ledgers.Values.Where(l => !given.Contains(l.Code)))
                if (!all.Any(x => string.Equals(x.Text("Ledger Code")?.Trim(), ledger.Code, StringComparison.OrdinalIgnoreCase)))
                    Error(wb, sheet, null, "Ledger Code", ledger.Code, "022",
                        $"Ledger {ledger.Code} ({ledger.Name}) is not in the trial balance.", "Add a row for it, with 0 if it has no balance.");
            // R14 adds every row, so it waits until every row has passed pass 1; otherwise a row with a bad cell would show
            // twice, once as itself and once as a difference.
            if (all.Any(x => !x.Ok)) return;
            if (debit != credit)
                _result.Issues.Add(new OnbIssueItem(wb.Code, sheet.Id, null, null, Money(debit - credit), 'E', "ONB-TALLY-R14",
                    $"Debits total {Money(debit)} and credits total {Money(credit)}; the trial balance differs by {Money(Math.Abs(debit - credit))}.",
                    "Find the ledger whose balance is wrong or missing; Σ Debit must equal Σ Credit to the paisa."));
        }

        // ================================================================ helpers

        static (int Row, object? Value)? Setting(Dictionary<string, (int Row, object? Value)> settings, string name) =>
            settings.TryGetValue(OnboardingSchema.Key(name), out var v) && v.Value != null ? v : null;

        static string RuleHint(OnbColumn col) =>
            col.Type switch
            {
                OnbType.Date => "Enter a date as dd-mm-yyyy" + (col.AllowFuture ? "." : ", on or before the position date."),
                OnbType.Amount => "Enter rupees as a plain positive number with at most 2 decimals.",
                OnbType.WholeRupees => "Enter whole rupees.",
                OnbType.Rate => "Enter the rate as a percentage with at most 2 decimals, for example 9.5.",
                OnbType.Integer => "Enter a whole number.",
                OnbType.List or OnbType.YN => "Choose a value from the drop-down.",
                _ => string.IsNullOrEmpty(col.Rule) ? "Correct the value." : col.Rule + "."
            };

        public static string Money(decimal d) => d.ToString("N2", India);
        /// <summary>"an Assets", "a Liabilities": the class name with its article.</summary>
        static string A(object? ledgerClass)
        {
            var name = ledgerClass?.ToString() ?? "";
            return ("AEIOU".Contains(name.FirstOrDefault()) ? "an " : "a ") + name;
        }

        static string Money(double d) => Money((decimal)d);

        static string Display(object? v) => v switch
        {
            null => "",
            DateTime d => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            double d => d.ToString("0.##", CultureInfo.InvariantCulture),
            string s => s.Trim(),
            _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
        };

        static string Code(OnbSheet sheet, string n) => $"ONB-{sheet.Id}-{n}";

        void Error(OnbWorkbook wb, OnbSheet sheet, int? row, string? column, string? value, string n, string message, string? fix) =>
            _result.Issues.Add(new OnbIssueItem(wb.Code, sheet.Id, row, column, Truncate(value), 'E', Code(sheet, n), message, fix));

        void Warn(OnbWorkbook wb, OnbSheet sheet, int? row, string? column, string? value, string n, string message, string? fix) =>
            _result.Issues.Add(new OnbIssueItem(wb.Code, sheet.Id, row, column, Truncate(value), 'W', Code(sheet, n), message, fix));

        static string? Truncate(string? s) => s == null ? null : s.Length <= 200 ? s : s[..200];
    }
}
