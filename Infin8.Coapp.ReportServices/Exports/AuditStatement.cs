using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public sealed class AuditStatement(string format, string society, string? address, string title, string period, string branch)
{
    private readonly MemberRegister.Heading heading = MemberRegister.Heading.Create(society, address, title, period, branch, null, null, null);
    private readonly List<SheetRow> rows = [];
    private readonly List<int> breaks = [];

    // The leading cells identify the account. Amounts always occupy the same columns in
    // detail, group totals and grand totals, including when both receipt and payment sides exist.
    private void Schedule<T>(IReadOnlyList<T> data, string[] labels, Func<T, string?> group,
        Func<T, object?[]> identifiers, Func<T, double[]> amounts, string? section = null)
    {
        if (rows.Count > 0) breaks.Add(rows.Count);
        if (section != null) rows.Add(new([new(section, labels.Length)], Emphasis: true));
        rows.Add(new(labels.Select(l => new SheetCell(l)).ToList(), Header: true));
        if (data.Count == 0) { rows.Add(new([new("No records for this selection.", labels.Length)])); return; }
        int serial = 0;
        var total = new double[amounts(data[0]).Length];
        int span = labels.Length - total.Length;
        foreach (var g in data.GroupBy(group))
        {
            var sum = new double[total.Length];
            if (!string.IsNullOrWhiteSpace(g.Key)) rows.Add(new([new(g.Key, labels.Length)], Emphasis: true));
            foreach (var item in g)
            {
                var values = amounts(item);
                List<SheetCell> cells = [new(++serial), .. identifiers(item).Select(x => new SheetCell(x)), .. values.Select(x => new SheetCell(x))];
                rows.Add(new(cells));
                for (int i = 0; i < values.Length; i++) { sum[i] += values[i]; total[i] += values[i]; }
            }
            if (!string.IsNullOrWhiteSpace(g.Key)) AddTotal($"{g.Key} total", span, sum);
        }
        AddTotal("Grand total", span, total);
    }

    private void AddTotal(string label, int span, double[] values) =>
        rows.Add(new([new(label, span), .. values.Select(x => new SheetCell(x))], Emphasis: true));

    private byte[] Write(params double[] widths)
    {
        var table = new ReportTable([], widths, rows);
        table.PageBreaks.UnionWith(breaks);
        return StatementTableExport.Write(format, heading, table, "Audit schedule", sectionHeaders: breaks.Count > 0, landscapePaper: true, matchPrintedPages: breaks.Count > 0);
    }

    public byte[] Members(List<rptMemberTrn> data, bool paymentFirst)
    {
        Schedule(data, ["Sl No", "Member No", "Personal No", "Name", "Opening", paymentFirst ? "Payments" : "Receipts",
            paymentFirst ? "Receipts" : "Payments", "Closing"], d => d.Led_Name, d => [d.MemberNo, d.PerNo, d.MemberName],
            d => [d.Amt_OB, paymentFirst ? d.Pmt_Amt : d.Rpt_Amt, paymentFirst ? d.Rpt_Amt : d.Pmt_Amt, d.Amt_CB]);
        return Write(.65, 1.1, 1.1, 2.6, 1.3, 1.3, 1.3, 1.3);
    }

    public byte[] Ledger(List<rptFALedgerTrn> data)
    {
        Schedule(data, ["Sl No", "Ledger", "Opening", "Receipts", "Payments", "Closing"],
            d => $"{d.Fnl_Name} · {d.Grp_Name}", d => [d.Led_Name], d => [d.OB_Amt, d.Tot_Rpt_Amt, d.Tot_Pmt_Amt, d.CB_Amt]);
        return Write(.65, 3.1, 1.5, 1.5, 1.5, 1.5);
    }

    public byte[] Dividend(List<rptFADividend> data)
    {
        Schedule(data, ["Sl No", "Member No", "Member name", "Opening", "Dividend", "Paid", "Closing"],
            _ => null, d => [d.MemberNo, d.MemberName], d => [d.Int_OB, d.IntCalc_Amt, d.IntPaid_Amt, d.Int_CB]);
        return Write(.65, 1.2, 2.8, 1.35, 1.35, 1.35, 1.35);
    }

    public byte[] Deposits(List<rptTermDepositOutstanding> data)
    {
        Schedule(data, ["Sl No", "Bond No", "Member No", "Name", "Bond date", "Interest applied", "Principal opening",
            "Receipts", "Payments", "Principal closing", "Interest opening", "Payable", "Paid", "Interest closing"],
            d => d.TDScheme_Name, d => [d.TD_No, d.MemberNo, d.MemberName, d.ValueDate, d.InterestAppliedDate],
            d => [d.Deposit_OB, d.DepositReceiptAmount, d.DepositPaidAmount, d.Deposit_OB + d.DepositReceiptAmount - d.DepositPaidAmount,
                d.Interest_OB, d.InterestCalculatedAmount, d.InterestPaidAmount, d.Interest_OB + d.InterestCalculatedAmount - d.InterestPaidAmount]);
        return Write(.5, 1.05, .9, 1.8, 1.1, 1.1, 1.25, 1.25, 1.25, 1.25, 1.1, 1.1, 1.1, 1.15);
    }

    public byte[] Interest(List<rptFAFDIntPaidPayable> data)
    {
        Schedule(data, ["Sl No", "Member No", "Name", "FD No", "Bond date", "Maturity date", "Rate (%)", "Deposit amount",
            "Interest opening", "Calculated in period", "Paid in period", "Interest payable"],
            _ => null, d => [d.MemberNo, d.MemberName, d.TD_No, d.ValueDate, d.MaturityDate, d.RateOfInterest],
            d => [d.DepositAmount, d.IntOB, d.IntCalcDuringPeriod, d.IntPaidDuringPeriod, d.IntPayable]);
        return Write(.55, .95, 2.1, 1.1, 1.15, 1.15, .72, 1.35, 1.2, 1.25, 1.25, 1.25);
    }

    public byte[] Loans(List<rptFALoanOutstanding> data, bool housingLayout)
    {
        string? Group(rptFALoanOutstanding d) => housingLayout || string.IsNullOrWhiteSpace(d.ReferName)
            ? d.Scheme_Name : $"{d.Scheme_Name} · {d.ReferName}";
        Schedule(data, ["Sl No", "Loan No", "Member No", "Name", "Loan date", "Disbursed to date", "Principal opening",
            "Issued in period", "Collected in period", "Principal closing", "Principal overdue"], Group,
            d => [d.Loan_No, d.MemberNo, d.MemberName, d.San_Date],
            d => [d.Disb_Amt, d.Prl_OB, d.PrlPayment, d.PrlColl_Amt, d.Prl_OS, d.Prl_OD], "Principal movements");
        if (data.Count > 0)
        {
            Schedule(data, ["Sl No", "Loan No", "Personal No", "Name", "Member No", "Interest opening", "Interest balance",
                "EMI interest balance", "Penal interest balance", "Accrued interest", "Principal overdue"], Group,
                d => [d.Loan_No, d.PerNo, d.MemberName, d.MemberNo],
                d => [d.Int_OB, d.Int_Bal, d.IOD_Bal, d.PI_Bal, d.AccruedInt, d.Prl_OD], "Interest balances");
            Schedule(data, ["Sl No", "Loan No", "Member No", "Name", "Up to 3 months", "4–6 months", "7–12 months",
                "13–24 months", "25–36 months", "Over 36 months", "Total overdue"], Group, d => [d.Loan_No, d.MemberNo, d.MemberName],
                d => [d.OD3M, d.OD3M_6M, d.OD7M_12M, d.OD13M_24M, d.OD25M_36M, d.OD37M_Above, d.Prl_OD], "Age of overdue principal");
        }
        return Write(.52, .95, .93, 1.9, 1.2, 1.3, 1.3, 1.3, 1.3, 1.35, 1.2);
    }
}
