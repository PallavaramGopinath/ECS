using System.Globalization;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

/// <summary>PDF and Excel consume the same saved sanction and share-capital snapshot as the printed note.</summary>
public static class EcsOfficeNoteExport
{
    public static byte[] Write(string format, OfficeNoteVM note, string branch)
    {
        if (format is not ("pdf" or "xlsx")) throw new ArgumentException("Select PDF or Excel.", nameof(format));
        if (note.Lines.Count == 0) throw new ArgumentException("Sanction not found.", nameof(note));
        var h = note.Lines[0];
        List<SheetRow> rows = [];
        void Text(string text, bool emphasis = false) => rows.Add(new([new(text, 5)], Emphasis: emphasis));
        void Amount(string label, double amount, bool emphasis = false) =>
            rows.Add(new([new(label, 4), new(amount)], Emphasis: emphasis));
        string Money(double amount) => amount.ToString("N2", CultureInfo.GetCultureInfo("en-IN"));
        Text($"Sanction {h.LoanSanction_Id} | Sanction date {h.SanctionDate:dd-MM-yyyy}", true);
        Text($"Member: {h.MemberNo} / {h.PerNo} | {h.MemberName}");
        Text($"Surety: {h.SuretymemberNo} / {h.SuretyPerNo} | {h.SuretymemberName}");
        Text($"Loan amount: {Money(h.LoanAmount)} | Period: {h.PeriodOfLoan} months | Instalment: {Money(h.InstalmentAmount)}");
        Text($"Gross pay: {Money(h.GrossPay)} | Total recovery: {Money(h.TotalReceiptAmount)}");
        Text($"Member held shares: {Money(note.ShareCapitalCalculation?.MemberHeldCapital ?? h.MemberShareCapitalAmount)} | Surety held shares: {Money(note.ShareCapitalCalculation?.SuretyHeldCapital ?? h.SurityShareCapitalAmount)}");
        Text($"Instalments completed: {h.NoOfInstalmentsCompleted} | Recovered: {h.NoOfInstalmentsRecovered}");
        Text($"Member defaulter: {(h.IsMemberBecomeDefaulter ? "Yes" : "No")} | Surety defaulter: {(h.isSurityBecomeDefaulter ? "Yes" : "No")}");
        if (note.ShareCapitalCalculation is { } c)
        {
            Text("Share-capital calculation", true);
            Text($"Business date {c.BusinessDate:dd-MM-yyyy} | Setup revision {c.SetupRevision} | Nearest Rs.10, midpoint upwards");
            if (c.NoMatchingReason != null) Text(c.NoMatchingReason);
            rows.Add(new([new("Selected existing loan"), new("Purpose"), new("Principal outstanding"),
                new("Principal recovered from proceeds"), new("Principal remaining in base")], Header: format == "xlsx", Emphasis: true));
            foreach (var loan in c.Loans)
                rows.Add(new([new(loan.LoanNo), new(loan.SchemeName), new(loan.PrincipalOutstanding),
                    new(c.RuleVersion >= 2 ? loan.PrincipalRecovery : 0), new(c.RuleVersion >= 2 ? loan.RemainingPrincipal : loan.PrincipalOutstanding)]));
            Amount(c.RuleVersion >= 2 ? "Selected principal remaining after recovery" : "Selected existing principal", c.SelectedPrincipalOutstanding, true);
            Amount("Current gross loan", c.CurrentLoanAmount);
            Amount($"Qualifying base × {c.Percentage:0.##}%", c.QualifyingBase);
            Amount(format == "pdf" ? "Requirement before Rs.10 rounding" : "Requirement before ₹10 rounding", c.RawRequirement);
            Amount("Total Required Share Capital", c.RequiredCapital, true);
            rows.Add(new([new("Person", 2), new("Held share capital"), new("Additional Share Capital to Recover", 2)], Header: format == "xlsx", Emphasis: true));
            rows.Add(new([new("Member", 2), new(c.MemberHeldCapital), new(c.RuleVersion >= 3 ? c.MemberRecoveryAmount : c.MemberShortfall, 2)]));
            if (c.SuretyId > 0)
                rows.Add(new([new("Surety", 2), new(c.SuretyHeldCapital), new(c.RuleVersion >= 3 ? c.SuretyRecoveryAmount : c.SuretyShortfall, 2)]));
            foreach (var choice in c.RecoveryChoices)
                Text($"{choice.Status}: calculated shortfall {Money(choice.Status == "MS" ? c.MemberShortfall : c.SuretyShortfall)}; user-selected recovery {Money(choice.Amount)}{(choice.Amount == 0 ? " (deduction cancelled)" : "")}.");
        }
        Text("Recoveries and payments", true);
        rows.Add(new([new("Sl No"), new("Recoveries"), new("Amount"), new("Particulars"), new("Amount")], Header: format == "xlsx", Emphasis: true));
        foreach (var line in note.Lines)
            rows.Add(new([new(line.SlNo), new(line.ReceiptDescription), new(string.IsNullOrEmpty(line.ReceiptDescription) ? null : line.ReceiptItem),
                new(line.PaymentDescription), new(string.IsNullOrEmpty(line.PaymentDescription) ? null : line.PaymentItem)]));
        Amount("Total Recovery", note.Lines.Sum(l => l.ReceiptItem), true);
        Text(note.Notes ?? "");
        Text(" ");
        rows.Add(new([new(note.FirstSignature, 2), new(note.SecondSignature), new(note.ThirdSignature, 2)]));
        var table = new ReportTable([], [.8, 1.8, 1.2, 1.3, 1.3], rows);
        var heading = MemberRegister.Heading.Create(note.SocietyName ?? "", null, note.ReportHeader ?? "Office Note",
            $"Sanction {h.LoanSanction_Id} | {h.SanctionDate:dd-MM-yyyy}", branch, null, null, null);
        return StatementTableExport.Write(format, heading, table, "Office Note");
    }
}
