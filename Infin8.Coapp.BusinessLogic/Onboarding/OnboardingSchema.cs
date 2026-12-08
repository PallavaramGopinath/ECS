namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>Value types of spec 37 §5.2.</summary>
    public enum OnbType { Text, Date, Amount, WholeRupees, Rate, Integer, YN, List, Code }

    /// <summary>M mandatory, C conditional (the rule says when), O optional (spec 37 §5.2).</summary>
    public enum OnbNeed { M, C, O }

    /// <summary>Ledger classes, in <c>fin_ledger_grp.fnl_id</c> order (1 Assets … 4 Expenditure).</summary>
    public enum OnbLedgerClass { None = 0, Assets = 1, Liabilities = 2, Income = 3, Expenditure = 4 }

    /// <summary>
    /// One column of a data sheet. <see cref="CodeOf"/> names the sheet whose key a Code column refers to; <see cref="Class"/>
    /// is the ledger class an S2 code must have; <see cref="Control"/> is the kind of sub-ledger the ledger controls (a ledger
    /// may control one kind only, spec 37 §6 S2). <see cref="AllowFuture"/> lets a date fall after the position date P.
    /// </summary>
    public sealed record OnbColumn(string Header, OnbType Type, OnbNeed Need, string Rule = "")
    {
        public string Key { get; } = OnboardingSchema.Key(Header);
        public int MaxLength { get; init; }
        public string[] Values { get; init; } = [];
        public string? CodeOf { get; init; }
        public OnbLedgerClass Class { get; init; }
        public string? Control { get; init; }
        public bool AllowFuture { get; init; }
        public string LoadsInto { get; init; } = "";
    }

    /// <summary>
    /// A data sheet. <see cref="Id"/> (S1, S10a, B1 …) starts the tab name and is how the reader finds the sheet, so a tab may
    /// be renamed after its id. <see cref="KeyColumns"/> must be unique within the sheet; <see cref="UniqueColumns"/> too, each
    /// on its own. A settings sheet (S10a, S11b) has the two columns Setting and Value, one row per <see cref="Settings"/> item.
    /// </summary>
    public sealed record OnbSheet(string Id, string Title, IReadOnlyList<OnbColumn> Columns)
    {
        public string TabName => $"{Id} {Title}".Length <= 31 ? $"{Id} {Title}" : $"{Id} {Title}"[..31];
        public string Description { get; init; } = "";
        public string[] KeyColumns { get; init; } = [];
        public string[] UniqueColumns { get; init; } = [];
        public IReadOnlyList<OnbColumn> Settings { get; init; } = [];
        public bool IsSettings => Settings.Count > 0;
        public OnbColumn? Column(string header) => Columns.FirstOrDefault(c => c.Key == OnboardingSchema.Key(header));
        public OnbColumn? Setting(string name) => Settings.FirstOrDefault(c => c.Key == OnboardingSchema.Key(name));
    }

    public sealed record OnbWorkbook(string Code, int Step, string FileName, string Title, IReadOnlyList<OnbSheet> Sheets)
    {
        public OnbSheet? Sheet(string id) => Sheets.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Spec 37 §5–§7: the workbooks, sheets and columns. The single source for the template writer, the reader, the
    /// Instructions sheet and the validator. Lengths follow the database where it is narrower than the spec (group, office
    /// and scheme names 50, ledger code 15, loan number prefix 3, designation 30).
    /// </summary>
    public static class OnboardingSchema
    {
        /// <summary>Raised when a sheet or column changes, so an older template is refused (§5.1).</summary>
        public const string TemplateVersion = "37.1";

        public const string Setup = "SETUP";
        public const string Ledgers = "LEDGERS";

        public const string InstructionsSheet = "Instructions";
        public const string ListsSheet = "Lists";
        public const string TemplateSheet = "_template";

        /// <summary>Header text reduced to letters and digits, upper case ("Bank Account No." → "BANKACCOUNTNO").</summary>
        public static string Key(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        // ---- lists ----
        public static readonly string[] Classes = ["Assets", "Liabilities", "Income", "Expenditure"];
        public static readonly string[] LedgerRoles =
        [
            "CASH", "BANK", "SHARE_CAPITAL", "DIVIDEND_PAYABLE", "MEMBER_SUSPENSE_RECEIVABLE", "MEMBER_SUSPENSE_PAYABLE",
            "STAFF_SUSPENSE_RECEIVABLE", "STAFF_SUSPENSE_PAYABLE"
        ];
        public static readonly string[] YesNo = ["Y", "N"];
        public static readonly string[] DepositKinds = ["THRIFT", "FAMILY_WELFARE", "OTHER"];
        public static readonly string[] DemandBases = ["FIXED", "PERCENT_OF_BASIC"];
        public static readonly string[] Frequencies = ["MONTHLY", "ANNUAL"];
        public static readonly string[] LoanCategories = ["MEMBER_LOAN", "FD_LOAN", "RD_LOAN", "STAFF_LOAN"];
        public static readonly string[] Repayments = ["EQUAL_PRINCIPAL", "EMI", "BULLET"];
        public static readonly string[] TdTypes = ["FD", "CASH_CERTIFICATE", "RD", "SECURITY_DEPOSIT"];
        public static readonly string[] PeriodUnits = ["DAYS", "MONTHS", "YEARS"];
        public static readonly string[] DepositRules = ["FD_PREMATURE_REDUCTION", "RD_PREMATURE_REDUCTION", "FD_LOAN_ELIGIBILITY", "RD_LOAN_ELIGIBILITY"];
        public static readonly string[] MemberIds = ["MEMBER_NO", "PERSONAL_NO"];
        /// <summary>Collection priority heads (spec 13): deposit heads DPI, D; loan heads LPI, LI, LP, LPA, LP1–LP3; others none.</summary>
        public static readonly string[] PriorityHeads = ["DPI", "D", "LPI", "LI", "LP", "LPA", "LP1", "LP2", "LP3", "RD", "DTO", "DBY"];
        public static readonly string[] DepositHeads = ["DPI", "D"];
        public static readonly string[] LoanHeads = ["LPI", "LI", "LP", "LP1", "LP2", "LP3"]; // LPA (advance on any open loan) takes no code
        public static readonly string[] ComponentTypes = ["EARNING", "DEDUCTION"];
        public static readonly string[] Methods = ["FIXED", "PERCENTAGE"];
        public static readonly string[] PayInfoTypes = ["DESIGNATION", "GRADE", "BLOOD_GROUP"];

        // ---- control kinds (one per ledger, spec 37 §6 S2 and §13) ----
        public const string CtlCash = "CASH", CtlBank = "BANK", CtlShare = "SHARE_CAPITAL", CtlDividend = "DIVIDEND_PAYABLE",
            CtlMemberSuspense = "MEMBER_SUSPENSE", CtlStaffSuspense = "STAFF_SUSPENSE", CtlDeposit = "MEMBER_DEPOSIT",
            CtlDepositIntPayable = "MEMBER_DEPOSIT_INTEREST_PAYABLE", CtlLoanPrincipal = "LOAN_PRINCIPAL",
            CtlLoanIntReceivable = "LOAN_INTEREST_RECEIVABLE", CtlLoanIntReserve = "LOAN_INTEREST_RESERVE",
            CtlTdDeposit = "TERM_DEPOSIT", CtlTdIntPayable = "TERM_DEPOSIT_INTEREST_PAYABLE", CtlPfEmployee = "EMPLOYEE_PF",
            CtlPfSociety = "SOCIETY_PF";

        /// <summary>Control kinds that §13 tallies; an opening on the wrong side of one of these is an error, not a warning.</summary>
        public static readonly HashSet<string> TalliedControls =
        [
            CtlShare, CtlDividend, CtlMemberSuspense, CtlStaffSuspense, CtlDeposit, CtlDepositIntPayable, CtlLoanPrincipal,
            CtlLoanIntReceivable, CtlLoanIntReserve, CtlTdDeposit, CtlTdIntPayable, CtlPfEmployee, CtlPfSociety
        ];

        static OnbColumn Ledger(string header, OnbNeed need, string rule = "", OnbLedgerClass cls = OnbLedgerClass.None,
            string? control = null, string loads = "") =>
            new(header, OnbType.Code, need, rule) { CodeOf = "S2", Class = cls, Control = control, LoadsInto = loads };

        static OnbColumn List(string header, OnbNeed need, string[] values, string rule = "", string loads = "") =>
            new(header, OnbType.List, need, rule) { Values = values, LoadsInto = loads };

        static OnbColumn Text(string header, OnbNeed need, int max, string rule = "", string loads = "") =>
            new(header, OnbType.Text, need, rule) { MaxLength = max, LoadsInto = loads };

        // ---------------------------------------------------------------- Workbook 1: Setup
        public static readonly OnbSheet S1 = new("S1", "Ledger Groups",
        [
            Text("Group Code", OnbNeed.M, 10, "Unique", "workbook key only"),
            Text("Group Name", OnbNeed.M, 50, "Unique", "grp_name"),
            List("Class", OnbNeed.M, Classes, "", "fnl_id 1 / 2 / 3 / 4"),
            new("Serial No", OnbType.Integer, OnbNeed.O, "Order in the final accounts") { LoadsInto = "grp_slno" },
        ]) { KeyColumns = ["Group Code"], UniqueColumns = ["Group Name"], Description = "The groups of the chart of accounts." };

        public static readonly OnbSheet S2 = new("S2", "Ledgers",
        [
            Text("Ledger Code", OnbNeed.M, 15, "Unique; the society's own ledger number", "led_no"),
            Text("Ledger Name", OnbNeed.M, 100, "Unique. At most 50 characters for BANK and suspense ledgers.", "led_name"),
            new("Group Code", OnbType.Code, OnbNeed.M, "A Group Code from S1; the ledger takes the group's class") { CodeOf = "S1", LoadsInto = "grp_id, led_type, led_realnominal" },
            List("Ledger Role", OnbNeed.O, LedgerRoles, "At most one role per ledger. Exactly one CASH, one SHARE_CAPITAL and one DIVIDEND_PAYABLE.", "map_general, map_banks, map_suspenseaccounts"),
            Text("Bank Account No", OnbNeed.C, 30, "Mandatory when the role is BANK", "map_banks.accountno"),
            List("Interest on Balance", OnbNeed.C, YesNo, "Suspense roles only", "map_suspenseaccounts.intcalc_application"),
            Ledger("Interest Ledger Code", OnbNeed.C, "Mandatory when Interest on Balance is Y", loads: "map_suspenseaccounts.intled_id"),
        ]) { KeyColumns = ["Ledger Code"], UniqueColumns = ["Ledger Name"], Description = "Every ledger of the society, with the role of the special ones." };

        public static readonly OnbSheet S3 = new("S3", "Pay Offices",
        [
            Text("Office Code", OnbNeed.M, 10, "Unique", "workbook key only"),
            Text("Office Name", OnbNeed.M, 50, "Unique", "refer_data.refername"),
            List("Recovery Through Office", OnbNeed.M, YesNo, "Y = salary recovery is sent to this office", "referfactoryrecovery"),
            Text("Notes", OnbNeed.O, 255, "", "refernotes"),
        ]) { KeyColumns = ["Office Code"], UniqueColumns = ["Office Name"], Description = "The offices that recover members' dues from salary." };

        public static readonly OnbSheet S4 = new("S4", "Member Deposit Types",
        [
            Text("Deposit Code", OnbNeed.M, 10, "Unique", "workbook key only"),
            Text("Deposit Name", OnbNeed.M, 60, "", "deposit_name"),
            List("Kind", OnbNeed.M, DepositKinds, "Exactly one THRIFT; at most one FAMILY_WELFARE. Surety Relief Fund and similar are OTHER.", "map_general"),
            Ledger("Deposit Ledger", OnbNeed.M, "A Liabilities ledger", OnbLedgerClass.Liabilities, CtlDeposit, "led_id"),
            Ledger("Interest Ledger", OnbNeed.C, "An Expenditure ledger; mandatory when Interest Rate is above 0", OnbLedgerClass.Expenditure, loads: "interest_led_id"),
            Ledger("Interest Payable Ledger", OnbNeed.O, "A Liabilities ledger. Blank = interest payable is not in the books.", OnbLedgerClass.Liabilities, CtlDepositIntPayable, "interest_payable_led_id (new)"),
            Ledger("Penal Ledger", OnbNeed.O, "An Income ledger", OnbLedgerClass.Income, loads: "pi_led_id"),
            List("Demand Basis", OnbNeed.M, DemandBases),
            new("Fixed Amount", OnbType.Amount, OnbNeed.C, "Mandatory for FIXED") { LoadsInto = "fixed_amount" },
            new("Percent of Basic", OnbType.Rate, OnbNeed.C, "Mandatory for PERCENT_OF_BASIC") { LoadsInto = "percentage" },
            new("Maximum Amount", OnbType.Amount, OnbNeed.O) { LoadsInto = "maximum_amount" },
            List("Frequency", OnbNeed.M, Frequencies, "", "frequency M / A"),
            new("Demand Month", OnbType.Integer, OnbNeed.C, "1 to 12; mandatory for ANNUAL") { LoadsInto = "demand_month" },
            List("Member Chooses Amount", OnbNeed.M, YesNo, "Y = each member has their own monthly amount", "is_option_allowed"),
            List("Demand Arrears", OnbNeed.M, YesNo, "", "is_arrear_demand_applicable"),
            new("Portion to Other Ledger %", OnbType.Rate, OnbNeed.O, "0 to 100") { LoadsInto = "percentage_towards_other_ledger" },
            Ledger("Other Ledger", OnbNeed.C, "Mandatory when the portion is above 0", loads: "other_led_id"),
            new("Interest Rate", OnbType.Rate, OnbNeed.M, "0 allowed") { LoadsInto = "deposit_roi_templates.interest_rate" },
            new("Penal Rate", OnbType.Rate, OnbNeed.O) { LoadsInto = "penal_interest_rate" },
            new("Rate With Effect From", OnbType.Date, OnbNeed.M, "On or before the cut-over date") { AllowFuture = true, LoadsInto = "wef" },
            new("Interest Period (months)", OnbType.Integer, OnbNeed.O, "Default 12") { LoadsInto = "interest_calculation_period" },
        ]) { KeyColumns = ["Deposit Code"], Description = "Thrift, family welfare and the other monthly member deposits." };

        public static readonly OnbSheet S5 = new("S5", "Loan Schemes",
        [
            Text("Scheme Code", OnbNeed.M, 10, "Unique", "workbook key only"),
            Text("Scheme Name", OnbNeed.M, 50, "", "scheme_name"),
            List("Category", OnbNeed.M, LoanCategories, "At most one RD_LOAN. More than one FD_LOAN is a warning.", "loan_type 1 / 3 / 4 / 5"),
            Ledger("Principal Ledger", OnbNeed.M, "An Assets ledger; several schemes may share one", OnbLedgerClass.Assets, CtlLoanPrincipal, "prlled_id"),
            Ledger("Interest Ledger", OnbNeed.M, "An Income ledger", OnbLedgerClass.Income, loads: "intled_id"),
            Ledger("Penal Ledger", OnbNeed.O, "An Income ledger; blank = the Interest Ledger", OnbLedgerClass.Income, loads: "piled_id"),
            Ledger("Interest Receivable Ledger", OnbNeed.O, "An Assets ledger. Blank = interest receivable is not in the books.", OnbLedgerClass.Assets, CtlLoanIntReceivable, "intrecled_id (new)"),
            Ledger("Interest Receivable Reserve Ledger", OnbNeed.C, "A Liabilities ledger; mandatory when Interest Receivable Ledger is given", OnbLedgerClass.Liabilities, CtlLoanIntReserve, "intrecresled_id (new)"),
            List("Repayment", OnbNeed.M, Repayments, "FD_LOAN and RD_LOAN are always BULLET", "inst_type"),
            new("Maximum Loan Amount", OnbType.Amount, OnbNeed.O) { LoadsInto = "maximumloanamount" },
            new("Maximum Period (months)", OnbType.Integer, OnbNeed.O) { LoadsInto = "maximumprincipalperiod" },
            Text("Loan No Prefix", OnbNeed.O, 3, "", "loannostartwith"),
            List("Surety Required", OnbNeed.O, YesNo, "", "issuritymemberrequired"),
        ]) { KeyColumns = ["Scheme Code"], Description = "Member, FD, RD and staff loan schemes. Rule columns (interest method and the like) come from the ECS default." };

        public static readonly OnbSheet S6 = new("S6", "Loan Interest Rates",
        [
            new("Scheme Code", OnbType.Code, OnbNeed.M, "A Scheme Code from S5") { CodeOf = "S5", LoadsInto = "scheme_id" },
            new("With Effect From", OnbType.Date, OnbNeed.M, "At least one row per scheme dated on or before the cut-over date") { AllowFuture = true, LoadsInto = "wef" },
            new("Rate", OnbType.Rate, OnbNeed.M, "For RD_LOAN: the margin over the highest RD rate") { LoadsInto = "roi" },
            new("Penal Rate", OnbType.Rate, OnbNeed.O) { LoadsInto = "pi" },
        ]) { KeyColumns = ["Scheme Code", "With Effect From"], Description = "Interest rates of the loan schemes." };

        public static readonly OnbSheet S7 = new("S7", "FD RD Schemes",
        [
            Text("Scheme Code", OnbNeed.M, 10, "Unique", "workbook key only"),
            Text("Scheme Name", OnbNeed.M, 50, "", "tdscheme_name"),
            List("Type", OnbNeed.M, TdTypes, "At most one SECURITY_DEPOSIT", "tdschemetype F / C / R / S"),
            new("Minimum Period", OnbType.Integer, OnbNeed.M) { LoadsInto = "minimumperiod" },
            new("Maximum Period", OnbType.Integer, OnbNeed.M, "At least the minimum") { LoadsInto = "maximumperiod" },
            List("Period Unit", OnbNeed.M, PeriodUnits, "", "periodtype D / M / Y"),
            Ledger("Deposit Ledger", OnbNeed.M, "A Liabilities ledger", OnbLedgerClass.Liabilities, CtlTdDeposit, "led_id"),
            Ledger("Interest Ledger", OnbNeed.M, "An Expenditure ledger", OnbLedgerClass.Expenditure, loads: "intled_id"),
            Ledger("Interest Payable Ledger", OnbNeed.O, "A Liabilities ledger. Blank = not in the books.", OnbLedgerClass.Liabilities, CtlTdIntPayable, "intpayableled_id (new)"),
            Ledger("Penal Ledger", OnbNeed.C, "An Income ledger; mandatory for RD", OnbLedgerClass.Income, loads: "piled_id"),
        ]) { KeyColumns = ["Scheme Code"], Description = "Fixed deposit, cash certificate, recurring deposit and security deposit schemes." };

        public static readonly OnbSheet S8 = new("S8", "FD RD Interest Rates",
        [
            new("Scheme Code", OnbType.Code, OnbNeed.M, "A Scheme Code from S7") { CodeOf = "S7", LoadsInto = "tdscheme_id" },
            new("With Effect From", OnbType.Date, OnbNeed.M) { AllowFuture = true, LoadsInto = "wef" },
            new("Period From", OnbType.Integer, OnbNeed.M) { LoadsInto = "periodbegin" },
            new("Period To", OnbType.Integer, OnbNeed.M, "At least Period From. Bands of one scheme, date and unit must not overlap.") { LoadsInto = "periodend" },
            List("Period Unit", OnbNeed.M, PeriodUnits, "", "periodtype"),
            new("Rate", OnbType.Rate, OnbNeed.M) { LoadsInto = "roi" },
            new("RD Penal Rate (% per month)", OnbType.Rate, OnbNeed.C, "Mandatory for RD schemes") { LoadsInto = "penalrateforrd" },
        ]) { Description = "Interest rate bands of the FD and RD schemes." };

        public static readonly OnbSheet S9 = new("S9", "Deposit Rules",
        [
            List("Rule", OnbNeed.M, DepositRules, "", "termdeposit_fctemplate / termdeposit_loaneligibletemplate td_type"),
            new("With Effect From", OnbType.Date, OnbNeed.M) { AllowFuture = true, LoadsInto = "tdfc_wef / wef_date" },
            new("Percent", OnbType.Rate, OnbNeed.M, "Reduction in rate for premature closure, or the % of the deposit that may be lent") { LoadsInto = "tdfc_roi / elig_per" },
        ]) { KeyColumns = ["Rule", "With Effect From"], Description = "Premature-closure reductions and loan eligibility on deposits." };

        public static readonly OnbSheet S10a = new("S10a", "Settings",
        [
            Text("Setting", OnbNeed.M, 60),
            Text("Value", OnbNeed.O, 60),
            Text("Rule", OnbNeed.O, 400, "Guidance written by the template; ignored on upload"),
        ])
        {
            Description = "Society settings, one per row.",
            Settings =
            [
                List("Member Identified By", OnbNeed.M, MemberIds, "", "map_general.ismemno"),
                new("Retirement Age (years)", OnbType.Integer, OnbNeed.M, "18 to 80") { LoadsInto = "tsisretirementageinmonths (× 12)" },
                new("Maximum Loan Limit", OnbType.Amount, OnbNeed.O) { LoadsInto = "maxloanlimit" },
                new("Minimum Instalments Before a Fresh Loan", OnbType.Integer, OnbNeed.O) { LoadsInto = "mininstalmentsforloan" },
                new("Share Capital % of Loan Outstanding", OnbType.Rate, OnbNeed.O) { LoadsInto = "sharecapitalpercentageonloanos" },
                new("Demand Restricted Amount", OnbType.WholeRupees, OnbNeed.O) { LoadsInto = "demandrestrictedamount" },
                List("FD Interest on Monthly Basis", OnbNeed.O, YesNo, "", "isfdintcalconmonthbasis"),
                new("Share Face Value", OnbType.Amount, OnbNeed.M, "Above 0") { LoadsInto = "share face value" },
                Ledger("Excess Recovery Ledger", OnbNeed.M, "A ledger with the role MEMBER_SUSPENSE_PAYABLE", loads: "mem_collection_priority DBY"),
                Text("Last Salary Month Paid", OnbNeed.O, 8, "mmm-yyyy, for example Mar-2026", "first payroll month"),
            ]
        };

        public static readonly OnbSheet S10b = new("S10b", "Collection Priority",
        [
            new("Priority No", OnbType.Integer, OnbNeed.M, "Unique, 1 to n") { LoadsInto = "priorityno" },
            List("Head", OnbNeed.M, PriorityHeads, "", "prioritytype"),
            new("Scheme or Deposit Code", OnbType.Code, OnbNeed.C, "A Deposit Code (S4) for DPI and D; a Scheme Code (S5) for LPI, LI, LP and LP1 to LP3; blank for RD, DTO, DBY and LPA") { LoadsInto = "scheme_id / deposit_id" },
        ]) { KeyColumns = ["Priority No"], Description = "The order in which a salary recovery is appropriated." };

        public static readonly OnbSheet S11a = new("S11a", "Pay Components",
        [
            Text("Component Code", OnbNeed.M, 10, "Unique. BP, DA, HRA, CCA, MA, PF, VPF and SOC keep their usual meanings.", "component_code"),
            Text("Component Name", OnbNeed.M, 60, "", "component_name"),
            List("Type", OnbNeed.M, ComponentTypes, "", "component_type 1 / 2"),
            Ledger("Ledger Code", OnbNeed.M, loads: "led_id"),
            List("Method", OnbNeed.M, Methods, "", "calculation_method"),
            Text("Basis", OnbNeed.C, 10, "Another Component Code; mandatory for PERCENTAGE (for example DA on BP)", "calculation_basis"),
            new("Maximum", OnbType.Amount, OnbNeed.O) { LoadsInto = "maximum_amount" },
            List("DA Applicable", OnbNeed.O, YesNo, "", "is_da_applicable"),
            new("Display Order", OnbType.Integer, OnbNeed.O) { LoadsInto = "display_order" },
        ]) { KeyColumns = ["Component Code"], Description = "Earnings and deductions of the pay slip." };

        public static readonly OnbSheet S11b = new("S11b", "Pay and PF Settings",
        [
            Text("Setting", OnbNeed.M, 60),
            Text("Value", OnbNeed.O, 60),
            Text("Rule", OnbNeed.O, 400, "Guidance written by the template; ignored on upload"),
        ])
        {
            Description = "Payroll and provident fund settings, one per row.",
            Settings =
            [
                new("With Effect From", OnbType.Date, OnbNeed.M) { AllowFuture = true, LoadsInto = "pay_template.wef" },
                new("DA %", OnbType.Rate, OnbNeed.O) { LoadsInto = "da_percent" },
                new("PF %", OnbType.Rate, OnbNeed.O) { LoadsInto = "pf_percent" },
                new("PF Interest Rate", OnbType.Rate, OnbNeed.O) { LoadsInto = "pf_roi" },
                Ledger("Salary Ledger", OnbNeed.M, "An Expenditure ledger", OnbLedgerClass.Expenditure, loads: "salary_led_id"),
                Ledger("Employee PF Ledger", OnbNeed.M, "A Liabilities ledger", OnbLedgerClass.Liabilities, CtlPfEmployee, "emp_pf_led_id"),
                Ledger("VPF Ledger", OnbNeed.O, "A Liabilities ledger; blank = the Employee PF Ledger", OnbLedgerClass.Liabilities, CtlPfEmployee, "tally only"),
                Ledger("Society PF Ledger", OnbNeed.M, "A Liabilities ledger", OnbLedgerClass.Liabilities, CtlPfSociety, "banks_pf_led_id"),
                Ledger("Interest on PF Ledger", OnbNeed.M, loads: "int_on_pf_led_id"),
                Ledger("Ex-gratia Ledger", OnbNeed.M, loads: "exgratia_led_id"),
                Ledger("Bonus Ledger", OnbNeed.M, loads: "bonus_led_id"),
                List("PF Fund Kept by the Society", OnbNeed.M, YesNo, "N = PF goes to EPFO"),
            ]
        };

        public static readonly OnbSheet S11c = new("S11c", "Designations and Grades",
        [
            List("Type", OnbNeed.M, PayInfoTypes, "", "pay_info_type 1 / 2 / 3"),
            Text("Name", OnbNeed.M, 30, "Unique within its type", "pay_info_name"),
        ]) { KeyColumns = ["Type", "Name"], Description = "Every designation used for an employee must be listed here." };

        public static readonly OnbWorkbook SetupWorkbook = new(Setup, 1, "ONB-1-Setup.xlsx", "Setup",
            [S1, S2, S3, S4, S5, S6, S7, S8, S9, S10a, S10b, S11a, S11b, S11c]);

        // ---------------------------------------------------------------- Workbook 2: Ledger openings
        public static readonly OnbSheet B1 = new("B1", "Opening Trial Balance",
        [
            new("Ledger Code", OnbType.Code, OnbNeed.M, "Every S2 ledger exactly once (a zero balance is allowed)") { CodeOf = "S2", LoadsInto = "fin_ledger_trn.led_id" },
            Text("Ledger Name", OnbNeed.O, 100, "If given, must match S2"),
            new("Debit", OnbType.Amount, OnbNeed.C, "Only one of Debit and Credit may be above 0"),
            new("Credit", OnbType.Amount, OnbNeed.C),
        ]) { KeyColumns = ["Ledger Code"], Description = "The balance of every ledger as at the position date." };

        public static readonly OnbWorkbook LedgersWorkbook = new(Ledgers, 2, "ONB-2-Ledgers.xlsx", "Ledger openings", [B1]);

        public static readonly IReadOnlyList<OnbWorkbook> Workbooks = [SetupWorkbook, LedgersWorkbook];

        public static OnbWorkbook? Workbook(string? code) =>
            Workbooks.FirstOrDefault(w => string.Equals(w.Code, code, StringComparison.OrdinalIgnoreCase));
    }
}
