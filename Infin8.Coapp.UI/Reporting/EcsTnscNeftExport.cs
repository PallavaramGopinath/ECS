using System.Globalization;
using System.Text;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.UI.Reporting;

internal static class EcsTnscNeftExport
{
    internal static IReadOnlyList<string> StatementColumns { get; } = [
        "Account No", "Amount", "Beneficiary Account No", "SL No", "Commission", "IFS Code",
        "Sender Name", "Sender Narration", "Beneficiary Name", "Receiver Narration", "Sender Type",
        "Receiver Type", "E Mail Id"
    ];

    private static readonly double[] StatementWidths = [1.65, 1.05, 1.65, .8, 1, 1.1, 2.2, 2, 2, 2, 1, 1.1, 2.5];

    internal static byte[] StatementExcel(EcsNeftStatementVM statement) =>
        ReportWorkbook.Write([
            new ReportSheet("NEFT Statement", [], StatementWidths,
                Rows(statement).Select(values => Row(values)).Prepend(Header(StatementColumns)))
            { Landscape = true, FrozenRows = 1 }
        ]);

    internal static byte[] StatementCsv(EcsNeftStatementVM statement)
    {
        // TSIS uses "Ref No" for the same line sequence that the workbook labels "SL No".
        var header = StatementColumns.Select((name, index) => index == 3 ? "Ref No" : name);
        var csv = new StringBuilder().AppendJoin(',', header).Append("\r\n");
        foreach (var row in Rows(statement))
            csv.AppendJoin(',', row.Select(CsvField)).Append("\r\n");
        return Encoding.UTF8.GetBytes(csv.ToString());
    }

    private static IEnumerable<object?[]> Rows(EcsNeftStatementVM statement) =>
        statement.Payments.Select((p, index) => new object?[]
        {
            statement.AccountNo, p.Amount, p.AccountNo, index + 1, 0.00m, p.Ifsc, statement.Remitter,
            p.Scheme, p.Name, p.Scheme, 11, 10, statement.Email
        });

    private static string CsvField(object? value)
    {
        var field = value is decimal amount ? amount.ToString("0.00", CultureInfo.InvariantCulture)
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        return field.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{field.Replace("\"", "\"\"")}\"" : field;
    }

    internal static byte[] CoveringExcel(EcsNeftStatementVM statement, string? voucherNo,
        DateTime voucherDate, IReadOnlyList<EcsDisbursementHistoryItemVM> loans)
    {
        var total = statement.Payments.Sum(p => p.Amount);
        var letter = new ReportSheet("Covering Letter", ["TNSC Bank NEFT covering letter"], [1.8, 2.3, 1.3, 1.5],
        [
            Row("Date", new SheetCell(voucherDate, NumberFormat: "d")),
            Row("To", new SheetCell("The Branch Manager, TNSC Bank", Span: 3)),
            Row("From", new SheetCell(statement.Remitter, Span: 3)),
            Row("Subject", new SheetCell("NEFT for ECS loan disbursement", Span: 3)),
            Row(""),
            Row(new SheetCell("Please debit our account and remit the amounts in the attached Bank Net sheet.", Span: 4)),
            Row("Remitter’s account no.", new SheetCell(statement.AccountNo, Span: 3)),
            Row("Payment reference", statement.Reference, "Value date", new SheetCell(statement.ValueDate, NumberFormat: "d")),
            Row("Voucher no.", new SheetCell(voucherNo, Span: 3)),
            Row("Beneficiaries", statement.Payments.Count, "Total (INR)", total),
            Row(""),
            Row("For", new SheetCell(statement.Remitter, Span: 3)),
            Row(""),
            Row("Authorised signature")
        ]);

        var schedule = new List<SheetRow>
        {
            Row("Remitter’s name", new SheetCell(statement.Remitter, Span: 7)),
            Row("Remitter’s account no.", new SheetCell(statement.AccountNo, Span: 2), "Payment reference",
                new SheetCell(statement.Reference, Span: 2), "Value date", new SheetCell(statement.ValueDate, NumberFormat: "d")),
            Row("Voucher no.", new SheetCell(voucherNo, Span: 2), "Details of payment", "NEFT"),
            Header(["Sl No", "Beneficiary Account No", "Beneficiary Name", "Per No", "Member No", "Net Amount (INR)", "Bill No", "IFSC"])
        };
        schedule.AddRange(CoveringRows(statement, loans).Select((r, index) =>
            Row(index + 1, r.AccountNo, r.Name, r.PerNo, r.MemberNo, r.NetAmount, r.BillNo, r.Ifsc)));
        schedule.Add(new SheetRow([new SheetCell("Total", Span: 5), new SheetCell(total)], Emphasis: true));

        return ReportWorkbook.Write([letter,
            new ReportSheet("Bank Net", ["BANK NET"], [1.55, 1.75, 2.2, 1.35, 1, 1.3, 1.15, 1.15], schedule)
            { Landscape = true, FrozenRows = 5 }
        ]);
    }

    private static IEnumerable<EcsTnscCoveringRowVM> CoveringRows(EcsNeftStatementVM statement,
        IReadOnlyList<EcsDisbursementHistoryItemVM> loans)
    {
        if (statement.TnscCoveringRows is { Count: > 0 } saved)
            return saved;

        // Earlier vouchers saved the bank payments only. Include bill details when the saved
        // member number and amount identify those loans, retaining the original bank details.
        var byMember = loans.ToLookup(l => l.MemberNo?.Trim(), StringComparer.OrdinalIgnoreCase);
        var paymentCounts = statement.Payments.ToLookup(p => p.MemberNo?.Trim(), StringComparer.OrdinalIgnoreCase);
        return statement.Payments.SelectMany(payment =>
        {
            var memberNo = payment.MemberNo?.Trim();
            var matches = byMember[memberNo];
            if (!string.IsNullOrEmpty(memberNo) && paymentCounts[memberNo].Count() == 1
                && matches.Sum(l => (decimal)l.NetPaid) == payment.Amount)
                return matches.Select(l => new EcsTnscCoveringRowVM(payment.AccountNo, payment.Name,
                    l.PerNo, payment.MemberNo, (decimal)l.NetPaid, l.LoanNo, payment.Ifsc));

            return [new EcsTnscCoveringRowVM(payment.AccountNo, payment.Name, null, payment.MemberNo,
                payment.Amount, null, payment.Ifsc)];
        });
    }

    private static SheetRow Header(IEnumerable<string> labels) =>
        new(labels.Select(label => new SheetCell(label)).ToList(), Header: true);

    private static SheetRow Row(params object?[] values) =>
        new(values.Select(value => value as SheetCell ?? new SheetCell(value)).ToList());
}
