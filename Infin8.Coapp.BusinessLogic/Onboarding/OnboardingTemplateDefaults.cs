using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Spec 37 §6: turns the template society's masters into the pre-filled rows of a new society's Setup workbook. The
    /// template society's ids become short workbook codes (G1, L001, PO1, D1, LS1, TS1); a ledger keeps its own number when
    /// it has a unique one. Only rows the workbook can express are copied: loan types other than member, FD, RD and staff
    /// loans are left out. Whatever the template society's data gets wrong, the validator reports when the society uploads.
    /// No database.
    /// </summary>
    public static class OnboardingTemplateDefaults
    {
        /// <summary>Face value of a share until it becomes a society setting (spec 37 §17, item 12).</summary>
        const double ShareFaceValue = 10;

        public static Dictionary<string, List<Dictionary<string, object?>>> Build(OnboardingTemplateMastersVM m)
        {
            var sheets = new Dictionary<string, List<Dictionary<string, object?>>>();
            List<Dictionary<string, object?>> Sheet(string id) => sheets.TryGetValue(id, out var rows) ? rows : sheets[id] = [];

            // ---- S1 groups ----
            var groupCode = new Dictionary<decimal, string>();
            foreach (var (g, i) in m.Groups.Select((g, i) => (g, i)))
            {
                var code = groupCode[g.Id] = $"G{i + 1}";
                Sheet("S1").Add(new()
                {
                    ["Group Code"] = code,
                    ["Group Name"] = g.Name?.Trim(),
                    ["Class"] = g.FnlId is >= 1 and <= 4 ? OnboardingSchema.Classes[g.FnlId - 1] : null,
                    ["Serial No"] = g.SlNo > 0 ? (long)g.SlNo : null,
                });
            }

            // ---- S2 ledgers and roles ----
            var numbers = m.Ledgers.Where(l => !string.IsNullOrWhiteSpace(l.No)).GroupBy(l => l.No!.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ledgerCode = new Dictionary<decimal, string>();
            foreach (var (l, i) in m.Ledgers.Select((l, i) => (l, i)))
                ledgerCode[l.Id] = !string.IsNullOrWhiteSpace(l.No) && numbers.Contains(l.No.Trim()) && l.No.Trim().Length <= 15
                    ? l.No.Trim() : $"L{i + 1:000}";
            string? L(decimal? id) => id is { } v && ledgerCode.TryGetValue(v, out var c) ? c : null;

            var role = new Dictionary<decimal, string>();
            void Role(decimal id, string r) { if (ledgerCode.ContainsKey(id)) role.TryAdd(id, r); }
            if (m.General is { } g0)
            {
                Role(g0.CashLedId, "CASH");
                Role(g0.ShareCapitalLedId, "SHARE_CAPITAL");
                Role(g0.DividendLedId, "DIVIDEND_PAYABLE");
            }
            var bankAccount = m.Banks.GroupBy(b => b.LedId).ToDictionary(b => b.Key, b => b.First().AccountNo);
            foreach (var b in m.Banks) Role(b.LedId, "BANK");
            var suspense = new Dictionary<decimal, OnbMasterSuspense>();
            foreach (var s in m.Suspense)
            {
                var r = s.SusType switch
                {
                    1 => "MEMBER_SUSPENSE_RECEIVABLE", 2 => "MEMBER_SUSPENSE_PAYABLE",
                    5 => "STAFF_SUSPENSE_RECEIVABLE", 6 => "STAFF_SUSPENSE_PAYABLE", _ => null
                };
                if (r == null || !ledgerCode.ContainsKey(s.LedId) || role.ContainsKey(s.LedId)) continue;
                role[s.LedId] = r;
                suspense[s.LedId] = s;
            }
            foreach (var l in m.Ledgers)
            {
                role.TryGetValue(l.Id, out var r);
                suspense.TryGetValue(l.Id, out var s);
                bool interest = s != null && s.IntCalcApplication > 0;
                Sheet("S2").Add(new()
                {
                    ["Ledger Code"] = ledgerCode[l.Id],
                    ["Ledger Name"] = l.Name?.Trim(),
                    ["Group Code"] = groupCode.GetValueOrDefault(l.GroupId),
                    ["Ledger Role"] = r,
                    ["Bank Account No"] = r == "BANK" ? bankAccount.GetValueOrDefault(l.Id)?.Trim() : null,
                    ["Interest on Balance"] = s == null ? null : interest ? "Y" : "N",
                    ["Interest Ledger Code"] = interest ? L(s!.IntLedId) : null,
                });
            }

            // ---- S3 pay offices ----
            foreach (var (o, i) in m.Offices.Select((o, i) => (o, i)))
                Sheet("S3").Add(new()
                {
                    ["Office Code"] = $"PO{i + 1}",
                    ["Office Name"] = o.Name?.Trim(),
                    ["Recovery Through Office"] = o.FactoryRecovery ? "Y" : "N",
                    ["Notes"] = string.IsNullOrWhiteSpace(o.Notes) ? null : o.Notes.Trim(),
                });

            // ---- S4 member deposit types ----
            var depositCode = new Dictionary<decimal, string>();
            foreach (var (d, i) in m.Deposits.Select((d, i) => (d, i)))
            {
                var code = depositCode[d.Id] = $"D{i + 1}";
                bool percent = d.Percentage > 0 && d.FixedAmount == 0;
                bool annual = string.Equals(d.Frequency, "A", StringComparison.OrdinalIgnoreCase);
                Sheet("S4").Add(new()
                {
                    ["Deposit Code"] = code,
                    ["Deposit Name"] = d.Name?.Trim(),
                    ["Kind"] = m.General?.ThriftDepositId == d.Id ? "THRIFT" : m.General?.FamilyWelfareDepositId == d.Id ? "FAMILY_WELFARE" : "OTHER",
                    ["Deposit Ledger"] = L(d.LedId),
                    ["Interest Ledger"] = L(d.InterestLedId),
                    ["Penal Ledger"] = L(d.PiLedId),
                    ["Demand Basis"] = percent ? "PERCENT_OF_BASIC" : "FIXED",
                    ["Fixed Amount"] = percent ? null : d.FixedAmount,
                    ["Percent of Basic"] = percent ? d.Percentage : null,
                    ["Maximum Amount"] = d.MaximumAmount > 0 ? d.MaximumAmount : null,
                    ["Frequency"] = annual ? "ANNUAL" : "MONTHLY",
                    ["Demand Month"] = annual && d.DemandMonth is >= 1 and <= 12 ? (long)d.DemandMonth : null,
                    ["Member Chooses Amount"] = d.IsOptionAllowed ? "Y" : "N",
                    ["Demand Arrears"] = d.IsArrearDemandApplicable ? "Y" : "N",
                    ["Portion to Other Ledger %"] = d.PercentageTowardsOtherLedger > 0 ? d.PercentageTowardsOtherLedger : null,
                    ["Other Ledger"] = d.PercentageTowardsOtherLedger > 0 ? L(d.OtherLedId) : null,
                    ["Interest Rate"] = d.InterestRate ?? 0,
                    ["Penal Rate"] = d.PenalRate > 0 ? d.PenalRate : null,
                    ["Rate With Effect From"] = d.Wef?.ToDateTime(TimeOnly.MinValue),
                    ["Interest Period (months)"] = d.InterestCalculationPeriod > 0 ? (long)d.InterestCalculationPeriod : null,
                });
            }

            // ---- S5 / S6 loan schemes and rates ----
            var schemeCode = new Dictionary<long, string>();
            var category = new Dictionary<int, string> { [1] = "MEMBER_LOAN", [3] = "FD_LOAN", [4] = "RD_LOAN", [5] = "STAFF_LOAN" };
            foreach (var s in m.LoanSchemes.Where(s => category.ContainsKey(s.LoanType)))
            {
                var code = schemeCode[s.Id] = $"LS{schemeCode.Count + 1}";
                var cat = category[s.LoanType];
                Sheet("S5").Add(new()
                {
                    ["Scheme Code"] = code,
                    ["Scheme Name"] = s.Name?.Trim(),
                    ["Category"] = cat,
                    ["Principal Ledger"] = L(s.PrlLedId),
                    ["Interest Ledger"] = L(s.IntLedId),
                    ["Penal Ledger"] = s.PiLedId != s.IntLedId ? L(s.PiLedId) : null,
                    ["Repayment"] = cat is "FD_LOAN" or "RD_LOAN" ? "BULLET" : s.InstType switch { 1 => "EQUAL_PRINCIPAL", 2 => "EMI", _ => "BULLET" },
                    ["Maximum Loan Amount"] = s.MaximumLoanAmount > 0 ? s.MaximumLoanAmount : null,
                    ["Maximum Period (months)"] = s.MaximumPrincipalPeriod > 0 ? (long)s.MaximumPrincipalPeriod : null,
                    ["Loan No Prefix"] = string.IsNullOrWhiteSpace(s.LoanNoStartWith) ? null : s.LoanNoStartWith.Trim(),
                    ["Surety Required"] = s.SuretyRequired > 0 ? "Y" : "N",
                });
            }
            foreach (var r in m.LoanRates.Where(r => schemeCode.ContainsKey(r.SchemeId)))
                Sheet("S6").Add(new()
                {
                    ["Scheme Code"] = schemeCode[r.SchemeId],
                    ["With Effect From"] = r.Wef.Date,
                    ["Rate"] = r.Roi,
                    ["Penal Rate"] = r.Pi > 0 ? r.Pi : null,
                });

            // ---- S7 / S8 term deposit schemes and rate bands ----
            var tdCode = new Dictionary<long, string>();
            foreach (var (s, i) in m.TdSchemes.Select((s, i) => (s, i)))
            {
                var code = tdCode[s.Id] = $"TS{i + 1}";
                Sheet("S7").Add(new()
                {
                    ["Scheme Code"] = code,
                    ["Scheme Name"] = s.Name?.Trim(),
                    ["Type"] = s.Type?.Trim().ToUpperInvariant() switch
                    {
                        "F" => "FD", "C" => "CASH_CERTIFICATE", "R" => "RD", "S" => "SECURITY_DEPOSIT", var other => other
                    },
                    ["Minimum Period"] = (long)s.MinimumPeriod,
                    ["Maximum Period"] = (long)s.MaximumPeriod,
                    ["Period Unit"] = Unit(s.PeriodType),
                    ["Deposit Ledger"] = L(s.LedId),
                    ["Interest Ledger"] = L(s.IntLedId),
                    ["Penal Ledger"] = L(s.PiLedId),
                });
            }
            foreach (var r in m.TdRates.Where(r => tdCode.ContainsKey(r.SchemeId)))
                Sheet("S8").Add(new()
                {
                    ["Scheme Code"] = tdCode[r.SchemeId],
                    ["With Effect From"] = r.Wef.Date,
                    ["Period From"] = (long)r.PeriodBegin,
                    ["Period To"] = (long)r.PeriodEnd,
                    ["Period Unit"] = Unit(r.PeriodType),
                    ["Rate"] = r.Roi,
                    ["RD Penal Rate (% per month)"] = r.PenalRateForRd > 0 ? r.PenalRateForRd : null,
                });

            // ---- S9 deposit rules ----
            foreach (var r in m.DepositRules)
            {
                var rule = (r.Kind, r.TdType) switch
                {
                    ("FC", 3) => "FD_PREMATURE_REDUCTION", ("FC", 4) => "RD_PREMATURE_REDUCTION",
                    ("LE", 1) => "FD_LOAN_ELIGIBILITY", ("LE", 2) => "RD_LOAN_ELIGIBILITY", _ => null
                };
                if (rule == null) continue;
                Sheet("S9").Add(new() { ["Rule"] = rule, ["With Effect From"] = r.Wef?.Date, ["Percent"] = r.Percent });
            }

            // ---- S10a settings, S10b collection priority ----
            var dby = m.Priorities.FirstOrDefault(p => string.Equals(p.Type?.Trim(), "DBY", StringComparison.OrdinalIgnoreCase));
            var general = m.General;
            Sheet("S10a").Add(new()
            {
                ["Member Identified By"] = general == null ? null : general.IsMemNo ? "MEMBER_NO" : "PERSONAL_NO",
                ["Retirement Age (years)"] = general?.RetirementAgeInMonths > 0 ? (long)(general.RetirementAgeInMonths / 12) : null,
                ["Maximum Loan Limit"] = general?.MaxLoanLimit > 0 ? general.MaxLoanLimit : null,
                ["Minimum Instalments Before a Fresh Loan"] = general?.MinInstalmentsForLoan > 0 ? (long)general.MinInstalmentsForLoan : null,
                ["Share Capital % of Loan Outstanding"] = general?.ShareCapitalPercentageOnLoanOs > 0 ? general.ShareCapitalPercentageOnLoanOs : null,
                ["Demand Restricted Amount"] = general?.DemandRestrictedAmount > 0 ? (long)general.DemandRestrictedAmount : null,
                ["FD Interest on Monthly Basis"] = general == null ? null : general.IsFdIntCalcOnMonthBasis ? "Y" : "N",
                ["Share Face Value"] = ShareFaceValue,
                ["Excess Recovery Ledger"] = L(dby?.LedId),
                ["Last Salary Month Paid"] = null,
            });
            foreach (var p in m.Priorities)
            {
                var head = p.Type?.Trim().ToUpperInvariant();
                string? code = null;
                if (head != null && OnboardingSchema.LoanHeads.Contains(head) && p.SchemeId is > 0) code = schemeCode.GetValueOrDefault(p.SchemeId.Value);
                if (head != null && OnboardingSchema.DepositHeads.Contains(head) && p.DepositId is > 0) code = depositCode.GetValueOrDefault(p.DepositId.Value);
                Sheet("S10b").Add(new() { ["Priority No"] = (long)p.No, ["Head"] = head, ["Scheme or Deposit Code"] = code });
            }

            // ---- S11 payroll ----
            foreach (var c in m.Components)
                Sheet("S11a").Add(new()
                {
                    ["Component Code"] = c.Code?.Trim(),
                    ["Component Name"] = c.Name?.Trim(),
                    ["Type"] = c.Type switch { 1 => "EARNING", 2 => "DEDUCTION", _ => null },
                    ["Ledger Code"] = L(c.LedId),
                    ["Method"] = c.Method?.Trim().ToUpperInvariant(),
                    ["Basis"] = string.IsNullOrWhiteSpace(c.Basis) ? null : c.Basis.Trim(),
                    ["Maximum"] = c.MaximumAmount > 0 ? c.MaximumAmount : null,
                    ["DA Applicable"] = c.IsDaApplicable ? "Y" : "N",
                    ["Display Order"] = c.DisplayOrder > 0 ? (long)c.DisplayOrder : null,
                });
            var pay = m.PayTemplate;
            Sheet("S11b").Add(new()
            {
                ["With Effect From"] = pay?.Wef?.Date,
                ["DA %"] = pay?.DaPercent > 0 ? pay.DaPercent : null,
                ["PF %"] = pay?.PfPercent > 0 ? pay.PfPercent : null,
                ["PF Interest Rate"] = pay?.PfRoi > 0 ? pay.PfRoi : null,
                ["Salary Ledger"] = L(pay?.SalaryLedId),
                ["Employee PF Ledger"] = L(pay?.EmpPfLedId),
                ["VPF Ledger"] = null,
                ["Society PF Ledger"] = L(pay?.BanksPfLedId),
                ["Interest on PF Ledger"] = L(pay?.IntOnPfLedId),
                ["Ex-gratia Ledger"] = L(pay?.ExGratiaLedId),
                ["Bonus Ledger"] = L(pay?.BonusLedId),
                ["PF Fund Kept by the Society"] = "Y",
            });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in m.PayInfo)
            {
                var type = p.Type switch { 1 => "DESIGNATION", 2 => "GRADE", 3 => "BLOOD_GROUP", _ => null };
                var name = p.Name?.Trim();
                if (type == null || string.IsNullOrEmpty(name) || name.All(ch => ch == '-') || !seen.Add($"{type}|{name}")) continue;
                Sheet("S11c").Add(new() { ["Type"] = type, ["Name"] = name });
            }
            return sheets;
        }

        static string? Unit(string? periodType) => periodType?.Trim().ToUpperInvariant() switch
        {
            "D" => "DAYS", "M" => "MONTHS", "Y" => "YEARS", null or "" => null, var other => other
        };
    }
}
