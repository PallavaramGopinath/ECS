using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public sealed class IncomeTaxStatement(string format, string society, string? address, string title, string period, string branch)
{
    private readonly MemberRegister.Heading heading = MemberRegister.Heading.Create(society, address, title, period, branch, null, null, null);
    private static SheetRow Row(params object?[] cells) => new(cells.Select(c => new SheetCell(c)).ToList());
    private static SheetRow Header(params string[] labels) => Row(labels) with { Header = true };
    private static SheetRow Total(int span, params double[] amounts) =>
        new([new("Total", span), ..amounts.Select(a => new SheetCell(a))], Emphasis: true);
    private static SheetRow Band(string text, int columns) => new([new(text, columns)], Emphasis: true);

    private byte[] Write(double[] widths, List<SheetRow> rows, int? nextSection = null)
    {
        var table = new ReportTable([], widths, rows);
        if (nextSection.HasValue) table.PageBreaks.Add(nextSection.Value);
        return StatementTableExport.Write(format, heading, table, "Income tax", sectionHeaders: nextSection.HasValue,
            landscapePaper: true, matchPrintedPages: nextSection.HasValue);
    }

    public byte[] Loans(List<rptITLoan> data)
    {
        List<SheetRow> rows = [Header("Sl No", "Member No", "Member name", "Loan No", "Sanction date", "Rate (%)",
            "Opening principal", "Issued", "Principal paid", "Closing principal")];
        int i = 0;
        foreach (var d in data) rows.Add(Row(++i, d.MemberNo, d.MemberName, d.Loan_No, d.Disb_Date, d.Roi,
            d.Loan_OpeningBalance, d.Loan_Issued, d.Loan_Collected, d.Loan_ClosingBalance));
        int? next = null;
        if (data.Count > 0)
        {
            rows.Add(Total(6, data.Sum(d => d.Loan_OpeningBalance), data.Sum(d => d.Loan_Issued),
                data.Sum(d => d.Loan_Collected), data.Sum(d => d.Loan_ClosingBalance)));
            next = rows.Count;
            rows.Add(Band("Member and loan particulars", 10));
            rows.Add(new([new("Sl No"), new("Member No"), new("Member name"), new("Loan No"), new("Address", 2),
                new("PAN"), new("Member type"), new("Outstanding over 3 years"), new("Confirmation")], Header: true));
            i = 0;
            foreach (var d in data)
                rows.Add(new([new(++i), new(d.MemberNo), new(d.MemberName), new(d.Loan_No), new(d.Address, 2),
                    new(d.PANNo), new(d.MemberType), new(d.Is_OS_MoreThan3Years), new(null)]));
            rows.Add(Band("TDS status is not recorded in the loan transactions used for this report.", 10));
        }
        return Write([.55, .95, 2.15, .95, 1.15, .9, 1.5, 1.35, 1.3, 1.35], rows, next);
    }

    public byte[] Shares(List<rptITShareCapital> data)
    {
        List<SheetRow> rows = [Header("Sl No", "Member No", "Member name", "Address", "PAN", "Latest receipt date",
            "Receipt mode", "Opening capital", "Received", "Paid", "Closing capital")];
        int i = 0;
        foreach (var d in data) rows.Add(Row(++i, d.MemberNo, d.MemberName, d.Address, d.PANNo, d.Trn_Date, d.ReceiptMode,
            d.Amt_OB, d.Rpt_Amt, d.Pmt_Amt, d.Amt_CB));
        if (data.Count > 0) rows.Add(Total(7, data.Sum(d => d.Amt_OB), data.Sum(d => d.Rpt_Amt), data.Sum(d => d.Pmt_Amt), data.Sum(d => d.Amt_CB)));
        return Write([.5, .9, 1.55, 2.4, 1.25, 1.1, .9, 1.3, 1.15, 1.15, 1.3], rows);
    }

    public byte[] Members(List<rptITMember> data)
    {
        List<SheetRow> rows = [Header("Sl No", "Member No", "Member name", "Category")];
        int i = 0;
        foreach (var d in data) rows.Add(Row(++i, d.MemberNo, d.MemberName, d.MemberType == 1 ? "A-Class Member" : "Associate Member"));
        if (data.Count > 0) rows.Add(new([new("Total members", 3), new(i)], Emphasis: true));
        return Write([.7, 1.3, 3, 2], rows);
    }

    public byte[] Deposits(List<rptITFixedDeposit> data)
    {
        List<SheetRow> rows = [Header("Sl No", "Member No", "Member name", "Deposit No", "Scheme", "Rate (%)",
            "Opening deposit", "Additions", "Repayments", "Closing deposit", "Interest paid")];
        int i = 0;
        foreach (var d in data) rows.Add(Row(++i, d.MemberNo, d.MemberName, d.TD_No, d.TDScheme_Name, d.RateOfInterest,
            d.Deposit_OB, d.Deposit_Received, d.Deposit_Paid, d.Deposit_CB, d.Interest_Paid));
        int? next = null;
        if (data.Count > 0)
        {
            rows.Add(Total(6, data.Sum(d => d.Deposit_OB), data.Sum(d => d.Deposit_Received), data.Sum(d => d.Deposit_Paid),
                data.Sum(d => d.Deposit_CB), data.Sum(d => d.Interest_Paid)));
            next = rows.Count;
            rows.Add(Band("Depositor particulars", 11));
            rows.Add(new([new("Sl No"), new("Member No"), new("Member name"), new("Deposit No"), new("Address", 4),
                new("PAN"), new("Aadhaar", 2)], Header: true));
            i = 0;
            foreach (var d in data) rows.Add(new([new(++i), new(d.MemberNo), new(d.MemberName), new(d.TD_No),
                new(d.Address, 4), new(d.PANNo), new(d.AadharNo, 2)]));
        }
        return Write([.55, .95, 1.9, 1.1, 1.45, .75, 1.3, 1.2, 1.2, 1.35, 1.2], rows, next);
    }

    public byte[] Certificate(System.Collections.IEnumerable data, string content, string? signatory, DateTime issued)
    {
        List<SheetRow> rows = [];
        double[] widths;
        switch (data)
        {
            case rptCertificateLoan[] loans:
                var loan = loans.Single();
                widths = [2.6, 1.4];
                rows.Add(Header("Repayment", "Amount"));
                rows.Add(Row("Principal", loan.PrlColl_Amt));
                rows.Add(Row("Interest", loan.IntColl_Amt));
                rows.Add(Total(1, loan.PrlColl_Amt + loan.IntColl_Amt));
                break;
            case List<rptCertificateFDLoan> secured:
                widths = [1.2, 1.3, 1.55, 1.4, 1.4, 1.5];
                rows.Add(Header("Loan No", "Sanction date", "Disbursed to date", "Principal paid", "Interest paid", "Closing principal"));
                foreach (var d in secured) rows.Add(Row(d.Loan_No, d.San_Date, d.Disb_Amt, d.PrlColl_Amt, d.IntColl_Amt, d.Loan_OS));
                rows.Add(Total(2, secured.Sum(d => d.Disb_Amt), secured.Sum(d => d.PrlColl_Amt), secured.Sum(d => d.IntColl_Amt), secured.Sum(d => d.Loan_OS)));
                break;
            case List<rptCertificateFDPayment> deposits:
                widths = [1.3, 2, 1.5, 1.5, 1.5];
                rows.Add(Header("Deposit No", "Deposit holder", "Deposit amount", "Principal paid", "Interest paid"));
                foreach (var d in deposits) rows.Add(Row(d.TD_No, d.TDH_Name, d.DepositAmount, d.DepositPaidAmount, d.InterestPaidAmount));
                rows.Add(Total(2, deposits.Sum(d => d.DepositAmount), deposits.Sum(d => d.DepositPaidAmount), deposits.Sum(d => d.InterestPaidAmount)));
                break;
            default: throw new ArgumentException("Unknown certificate dataset.", nameof(data));
        }
        rows.Insert(0, new([new(content, widths.Length)]));
        rows.Insert(0, Band($"Certificate date {issued:dd-MM-yyyy}", widths.Length));
        rows.Add(Band(string.IsNullOrWhiteSpace(signatory) ? "Authorised signatory" : signatory.Trim(), widths.Length));
        return Write(widths, rows);
    }
}
