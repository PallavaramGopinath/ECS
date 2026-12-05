using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public sealed class DividendStatement(string format, string society, string? address, string title, string period, string branch)
{
    private readonly MemberRegister.Heading heading = MemberRegister.Heading.Create(society, address, title, period, branch, null, null, null);

    private static SheetRow Detail(params object?[] values) => new(values.Select(v => new SheetCell(v)).ToList());
    private static SheetRow Header(params object?[] labels) => Detail(labels) with { Header = true };
    private static SheetRow Total(string label, int span, params object?[] values) =>
        new([new(label, span), ..values.Select(v => new SheetCell(v))], Emphasis: true);

    private byte[] Write(double[] widths, List<SheetRow> rows) =>
        StatementTableExport.Write(format, heading, new ReportTable([], widths, rows), "Dividends", landscapePaper: true);

    public byte[] WorkingSheet(List<rptDividendTDFWDWorking> data)
    {
        List<SheetRow> rows = [Header("Member No", "Member name", "Transaction date", "Receipts", "Payments",
            "Closing balance", "Days", "Dividend")];
        foreach (var member in data.GroupBy(d => d.Mem_Id))
        {
            foreach (var d in member)
                rows.Add(Detail(d.MemberNo, d.MemberName, d.Trn_Date, (double)d.Receipt_Amount,
                    d.Payment_Amount, d.Closing_Balance, d.NoOfDays, (double)d.Interest_Amount));
            rows.Add(Total($"Member {member.First().MemberNo} total", 3, member.Sum(d => (double)d.Receipt_Amount),
                member.Sum(d => d.Payment_Amount), null, member.Sum(d => d.NoOfDays), member.Sum(d => (double)d.Interest_Amount)));
        }
        if (data.Count > 0)
            rows.Add(Total("Grand total", 3, data.Sum(d => (double)d.Receipt_Amount), data.Sum(d => d.Payment_Amount),
                null, null, data.Sum(d => (double)d.Interest_Amount)));
        return Write([1, 2.4, 1.35, 1.3, 1.3, 1.45, .65, 1.3], rows);
    }

    public byte[] Pending(List<rptDividendIntOnTDPendingList> data, bool byYear)
    {
        if (!byYear)
            return MemberAmounts(data.Select(d => new MemberAmount(d.MemberNo, d.MemberName, d.PendingYear, d.PendingAmt)), "Pending amount");

        List<SheetRow> rows = [Header("Sl No", "Dividend year", "Member No", "Member name", "Pending amount")];
        int serial = 0;
        foreach (var year in data.GroupBy(d => d.PendingYear))
        {
            foreach (var d in year.OrderBy(d => d.MemberNo, StringComparer.Ordinal))
                rows.Add(Detail(++serial, year.Key, d.MemberNo, d.MemberName, d.PendingAmt));
            rows.Add(Total($"{year.Key} total", 4, year.Sum(d => d.PendingAmt)));
        }
        if (data.Count > 0) rows.Add(Total("Grand total", 4, data.Sum(d => d.PendingAmt)));
        return Write([.65, 2, 1, 2.8, 1.3], rows);
    }

    public byte[] Paid(List<rptDividendPaid> data) => MemberAmounts(data.Select(d => new MemberAmount(
        d.MemberNo, d.MemberName, $"{d.FromDate:dd-MM-yyyy} to {d.ToDate:dd-MM-yyyy}", d.DividendPaid)), "Dividend paid");

    public byte[] PaymentVoucher(List<rptDividendPaymentList> data) => MemberAmounts(data.Select(d => new MemberAmount(
        d.MemberNo, d.MemberName, d.DividendYear, d.DividendPaid)), "Dividend paid");

    private sealed record MemberAmount(string? Number, string? Name, string? Year, double Amount);

    private byte[] MemberAmounts(IEnumerable<MemberAmount> data, string amountLabel)
    {
        List<SheetRow> rows = [Header("Sl No", "Member No", "Member name", "Dividend year", amountLabel)];
        int serial = 0;
        double grandTotal = 0;
        foreach (var member in data.GroupBy(d => d.Number).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            serial++;
            foreach (var d in member) rows.Add(Detail(serial, d.Number, d.Name, d.Year, d.Amount));
            var subtotal = member.Sum(d => d.Amount);
            rows.Add(Total($"Member {member.Key} total", 4, subtotal));
            grandTotal += subtotal;
        }
        if (serial > 0) rows.Add(Total("Grand total", 4, grandTotal));
        return Write([.65, 1, 2.8, 2, 1.3], rows);
    }
}
