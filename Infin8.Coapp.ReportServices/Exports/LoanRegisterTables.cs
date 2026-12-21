using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public static class LoanRegisterTables
{
    private static SheetRow Row(params object?[] values) => new(values.Select(v => new SheetCell(v)).ToList());

    public static byte[] DemandCollectionBalance(ReportOutput output, List<rptLoanDCB> data)
    {
        List<SheetRow> rows = [Row("Loan no.", "Member no.", "Member name", "Particulars", "Principal", "Interest",
            "IOD", "Penal interest", "Total", "Advance during", "Advance applied¹", "Advance left¹", "Recovery %", "Principal outstanding", "Member due to") with { Header = true }];
        void Position(IEnumerable<rptLoanDCB> loans, string? loanNo, string? memberNo, string? name, bool total)
        {
            var group = loans.ToList();
            var first = new SheetCell(loanNo);
            var demand = group.Sum(r => r.TotalPrlDem + r.TotalIntDem + r.TotalIODDem + r.TotalPIDem);
            var collections = group.Sum(r => r.PrlColl_Amt + r.IntColl_Amt + r.IODColl_Amt + r.PIColl_Amt);
            void Line(string label, double principal, double interest, double iod, double pi, params object?[] extra)
            {
                var cells = new List<SheetCell> { first, new(memberNo), new(name), new(label), new(principal), new(interest),
                    new(iod), new(pi), new(principal + interest + iod + pi) };
                cells.AddRange(extra.Select(value => new SheetCell(value)));
                rows.Add(new(cells, Emphasis: total));
                first = new(null); memberNo = name = null;
            }
            Line("Demand", group.Sum(r => r.TotalPrlDem), group.Sum(r => r.TotalIntDem), group.Sum(r => r.TotalIODDem), group.Sum(r => r.TotalPIDem));
            Line("Collection", group.Sum(r => r.PrlColl_Amt), group.Sum(r => r.IntColl_Amt), group.Sum(r => r.IODColl_Amt), group.Sum(r => r.PIColl_Amt),
                group.Sum(r => r.AdvPrlDuring), group.Sum(r => r.AdvPrlBefore), group.Sum(r => r.AdvPrl),
                demand > 0 ? 100 * (collections + group.Sum(r => r.AdvPrlBefore)) / demand : 0);
            Line("Balance", group.Sum(r => r.PrlBal), group.Sum(r => r.IntBal), group.Sum(r => r.IODBal), group.Sum(r => r.PIBal),
                null, null, null, null, group.Sum(r => r.Loan_OS), group.Sum(r => r.Due_To));
        }
        foreach (var scheme in data.GroupBy(l => new { l.Scheme_Id, l.Scheme_Name }))
        {
            rows.Add(new([new(scheme.Key.Scheme_Name, 15)], Emphasis: true));
            foreach (var loan in scheme) Position([loan], loan.Loan_No, loan.MemberNo, loan.MemberName, false);
            Position(scheme, "Scheme total", null, scheme.Key.Scheme_Name, true);
        }
        if (data.Count > 0)
        {
            Position(data, "Grand total", null, null, true);
            rows.Add(new([new("¹ Advance applied and advance left refer to principal collected before the reporting period.", 15)]));
        }
        return output.WriteTable([], [1, .85, 1.9, 1.15, 1.1, 1.1, .8, .8, 1.2, .95, .95, .95, .85, 1.3, .95], rows);
    }

    public static byte[] OfficeNote(ReportOutput output, OfficeNoteVM note)
    {
        var s = note.Lines[0];
        List<SheetRow> rows = [];
        void Pair(string left, object? value, string right, object? other) =>
            rows.Add(new([new(left), new(value), new(right), new(other)]));
        Pair("Sanction no.", s.LoanSanction_Id.ToString("0"), "Sanction date", s.SanctionDate);
        Pair("Member no. / personal no.", Join(s.MemberNo, s.PerNo), "Member name", s.MemberName);
        Pair("Surety no. / personal no.", Join(s.SuretymemberNo, s.SuretyPerNo), "Surety name", s.SuretymemberName);
        Pair("Loan amount", s.LoanAmount, "Period (months)", s.PeriodOfLoan);
        Pair("Gross pay", (double)s.GrossPay, "Instalment amount", (double)s.InstalmentAmount);
        Pair("Member share capital", (double)s.MemberShareCapitalAmount, "Surety share capital", (double)s.SurityShareCapitalAmount);
        Pair("Instalments completed", s.NoOfInstalmentsCompleted, "Instalments recovered", s.NoOfInstalmentsRecovered);
        Pair("Member in default", s.IsMemberBecomeDefaulter ? "Yes" : "No", "Surety in default", s.isSurityBecomeDefaulter ? "Yes" : "No");
        rows.Add(Row("Recovery", "Amount", "Particulars", "Amount") with { Header = true });
        foreach (var l in note.Lines.OrderBy(l => l.SlNo))
            rows.Add(Row(l.ReceiptDescription, string.IsNullOrWhiteSpace(l.ReceiptDescription) ? null : (double?)l.ReceiptItem,
                l.PaymentDescription, string.IsNullOrWhiteSpace(l.PaymentDescription) ? null : (double?)l.PaymentItem));
        rows.Add(Row("Total recovery", s.TotalReceiptAmount, "Net payable", s.LoanAmount - s.TotalReceiptAmount) with { Emphasis = true });
        rows.Add(new([new(note.Notes, 4)]));
        rows.Add(new([new(note.FirstSignature), new(note.SecondSignature, 2), new(note.ThirdSignature)]));
        return output.WriteTable([], [1.5, 1.15, 1.65, 1.4], rows);
    }

    public static byte[] Ledger(ReportOutput output, List<rptLoanLedger> data, DateTime from)
    {
        bool daily=data.Any(x=>x.Interest?.Count>0);
        List<SheetRow> rows = [Row("Date", "Disbursed", daily ? "Earned PI" : "Demand PI", "Demand IOD", daily ? "Earned interest" : "Demand interest", "Demand principal",
            "Collected PI", "Collected IOD", "Collected interest", "Collected principal", "Balance PI", "Balance IOD",
            "Balance interest", "Principal due", "Principal outstanding") with { Header = true }];
        foreach (var loan in data.GroupBy(l => l.Loan_Id))
        {
            var h = loan.First();
            rows.Add(new([new($"{h.Scheme_Name}  ·  Loan {h.Loan_No}  ·  Member {h.MemberNo} / {h.PerNo}  ·  {h.MemberName}", 15)], Emphasis: true));
            rows.Add(new([new($"Sanctioned {MemberRegister.Amount(h.San_Amt)}  ·  Period {h.Prl_Prd} months  ·  Instalment {MemberRegister.Amount(h.Inst_Amt)}  ·  Interest {h.Roi:0.##}%  ·  Penal rate {h.Pi:0.##}%", 15)]));
            foreach (var l in loan)
                rows.Add(Row(l.Trn_Date < from ? "Opening" : (object)l.Trn_Date, l.Disb_Amt, l.PICalc_Amt, l.IODCalc_Amt,
                    l.IntCalc_Amt, l.Prl_Dem, l.PIColl_Amt, l.IODColl_Amt, l.IntColl_Amt, l.PrlColl_Amt,
                    l.PI_Bal, l.IOD_Bal, l.Int_Bal, l.Prl_OD, l.Prl_OS));
            var last = loan.Last();
            rows.Add(Row("Total / closing", loan.Sum(l => l.Disb_Amt), loan.Sum(l => l.PICalc_Amt), loan.Sum(l => l.IODCalc_Amt),
                loan.Sum(l => l.IntCalc_Amt), loan.Sum(l => l.Prl_Dem), loan.Sum(l => l.PIColl_Amt), loan.Sum(l => l.IODColl_Amt),
                loan.Sum(l => l.IntColl_Amt), loan.Sum(l => l.PrlColl_Amt), last.PI_Bal, last.IOD_Bal, last.Int_Bal, last.Prl_OD, last.Prl_OS) with { Emphasis = true });
            foreach(var x in last.Interest ?? [])
                rows.Add(new([new($"{x.Head} · unpaid {x.Ledger:N2} · unreleased {x.Unreleased:N2} · due {x.Due:N2} (overdue {x.Overdue:N2}) · projected {x.Projected:N2} · difference {x.Difference:N2} {x.Warning}",15)]));
        }
        return output.WriteTable([], [1.05, 1.1, .9, .9, 1, 1.1, .9, .9, 1, 1.1, .9, .9, 1, 1.1, 1.3], rows);
    }

    public static byte[] Disbursements(ReportOutput output, List<rptLoanDisbursementRegister> data)
    {
        List<SheetRow> rows = [Row("Date", "Member no.", "Personal no.", "Member / surety", "Loan no.", "Loan amount",
            "Recoveries", "Net paid", "Cheque / reference", "Cheque date", "Bank", "Signature") with { Header = true }];
        double gross = 0, recovered = 0;
        foreach (var sanction in data.GroupBy(s => s.SanctionId))
        {
            var s = sanction.First();
            gross += s.LoanAmount;
            recovered += s.TotalReceiptAmount;
            rows.Add(Row(s.VoucherDate, s.MemberNo, s.PerNo, s.MemberName, s.Loan_No, s.LoanAmount, s.TotalReceiptAmount,
                s.LoanAmount - s.TotalReceiptAmount, s.Fvb_Cheque_No, s.Fvb_Cheque_Date, s.Fvb_Bank_Name, null));
            if (!string.IsNullOrWhiteSpace(s.SuretymemberNo))
                rows.Add(Row("Surety", s.SuretymemberNo, s.SuretyPerNo, s.SuretymemberName));
            foreach (var line in sanction.Where(l => l.ReceiptItem > 0))
                rows.Add(new([new(null, 3), new(line.ReceiptDescription, 3), new(line.ReceiptItem)]));
        }
        if (data.Count > 0)
        {
            rows.Add(new([new("Grand total", 5), new(gross), new(recovered), new(gross - recovered)], Emphasis: true));
            var deductions = data.Where(s => s.ReceiptItem > 0).GroupBy(s => s.ReceiptDescription).OrderBy(g => g.Key);
            foreach (var g in deductions)
                rows.Add(new([new($"Recovery summary — {g.Key}", 6), new(g.Sum(s => s.ReceiptItem))]));
        }
        return output.WriteTable([], [1, .9, .9, 2.1, 1, 1.25, 1.2, 1.2, 1.2, 1, 1.5, 1], rows);
    }

    public static byte[] Reimbursements(ReportOutput output, List<rptLoanReimbursement> data)
    {
        List<SheetRow> rows = [Row("Sanction date", "Member no. / personal no.", "Member / bank details", "Loan no.", "Gross pay",
            "50% of gross", "25 × gross", "Loan amount", "Loan recovery", "Net amount", "Months", "Surety no. / personal no.",
            "Surety name", "Retirement member / surety") with { Header = true }];
        foreach (var s in data)
            rows.Add(Row(s.SanctionDate, Join(s.MemberNo, s.PerNo), Join(s.MemberName, s.BankName, s.SBAccountNo), s.Loan_No,
                s.GrossPay, s.BP50Percentage, s.BP25Times, s.LoanAmount, s.LoanRecovery, s.NetAmount, s.PeriodOfLoan,
                Join(s.SuretymemberNo, s.SuretyPerNo), s.SuretymemberName, Join(s.DORMember?.ToString("dd-MM-yyyy"), s.DORSuretyMember?.ToString("dd-MM-yyyy"))));
        if (data.Count > 0)
            rows.Add(new([new("Grand total", 4), new(data.Sum(s => s.GrossPay)), new(data.Sum(s => s.BP50Percentage)),
                new(null), new(data.Sum(s => s.LoanAmount)), new(data.Sum(s => s.LoanRecovery)), new(data.Sum(s => s.NetAmount))], Emphasis: true));
        return output.WriteTable([], [1, 1, 2.1, 1, 1, 1, 1.2, 1.2, 1.1, 1.2, .6, 1, 1.5, 1.1], rows);
    }

    private static string Join(params string?[] parts) =>
        string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
}
