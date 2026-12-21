using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public sealed class TermDepositStatement(string format, string society, string? address, string title, string period, string branch)
{
    private readonly MemberRegister.Heading heading = MemberRegister.Heading.Create(society, address, title, period, branch, null, null, null);

    private static SheetRow Detail(params object?[] cells) => new(cells.Select(v => new SheetCell(v)).ToList());
    private static SheetRow Columns(params object?[] labels) => Detail(labels) with { Header = true };
    private static SheetRow Total(params object?[] cells) => Detail(cells) with { Emphasis = true };
    private static SheetRow Band(string? label, int width) => new([new(label, width)], Emphasis: true);
    private static string Term(int months, int days) =>
        string.Join(" ", new[] { months == 0 ? null : $"{months}m", days == 0 ? null : $"{days}d" }.Where(x => x != null));

    private byte[] Write(double[] widths, List<SheetRow> rows, List<int>? breaks = null)
    {
        var table = new ReportTable([], widths, rows);
        if (breaks != null) table.PageBreaks.UnionWith(breaks);
        return StatementTableExport.Write(format, heading, table, "Term deposits", sectionHeaders: breaks != null);
    }

    private byte[] Reconciliation(DepositSchedule schedule,InterestReview? review)
    {
        List<SheetRow> rows=[Columns("Product / ID","Member","Head","Opening","Earned","Adjusted","Settled",
            "Closing","Unreleased","Due","Overdue","Projected","Ledger","Difference")];
        if(review?.Day is { } day)
            rows.Add(Band($"Day End payable {day.Payable:N2} · receivable {day.Receivable:N2} · overdue included in due · projections excluded",14));
        if(review?.Annual is { } annual)
        {
            rows.Add(Band($"Saved closing unpaid {annual.ClosingUnpaid:N2} · terms {annual.Terms} · member deposits {annual.Members}",14));
            foreach(var x in annual.Loans)
                rows.Add(Total("March loans",null,x.Head,x.Opening,x.Earned,x.Adjusted,x.Paid,x.Closing,null,null,null,null,null,null));
        }
        foreach(var g in schedule.Balances().Concat(schedule.Penalties ?? []).Concat(review?.Loans ?? []).GroupBy(x=>(x.Product,x.Head)))
        {
            foreach(var x in g)
            {
                rows.Add(Detail($"{x.Product} {x.Account}",x.Member.ToString(),x.Head,x.Opening,x.Earned,x.Adjusted,x.Settled,
                    x.Closing,x.Unreleased,x.Due,x.Overdue,x.Projected,x.Ledger,x.Difference));
                if(!x.Balanced) rows.Add(Band($"Review {x.Product} {x.Account} · {x.Warning} · credit {x.Credit:N2}",14));
            }
            rows.Add(Total(g.Key.Product,"Total",g.Key.Head,g.Sum(x=>x.Opening),g.Sum(x=>x.Earned),g.Sum(x=>x.Adjusted),
                g.Sum(x=>x.Settled),g.Sum(x=>x.Closing),g.Sum(x=>x.Unreleased),g.Sum(x=>x.Due),g.Sum(x=>x.Overdue),
                g.Sum(x=>x.Projected),g.Sum(x=>x.Ledger),g.Sum(x=>x.Difference)));
        }
        return Write([17,14,10,11,11,11,11,11,11,11,11,11,11,11],rows);
    }

    public byte[] Interest(DepositSchedule schedule, InterestReview? review=null)
    {
        if(schedule.MemberDeposits!=null) return Reconciliation(schedule,review);
        List<SheetRow> rows = [Columns("Deposit", "Holder", "Scheme", "Rate %", "Applied", "Calculated", "Paid", "Recorded OS", "Earned", "Earned OS", "Accrued")];
        foreach (var group in schedule.Lines.GroupBy(x => (x.Type,x.Scheme)))
        {
            foreach (var x in group)
                rows.Add(Detail(x.Number,x.Holder,x.Scheme,x.Rate,x.Applied?.ToString("dd-MM-yyyy"),x.Calculated,x.Paid,x.Recorded,x.Earned,x.Unpaid,x.Accrued));
            rows.Add(Total(group.Key.Type,"Subtotal",group.Key.Scheme,null,null,group.Sum(x=>x.Calculated),group.Sum(x=>x.Paid),
                group.Sum(x=>x.Recorded),group.Sum(x=>x.Earned),group.Sum(x=>x.Unpaid),group.Sum(x=>x.Accrued)));
        }
        var all = schedule.Lines;
        rows.Add(Total("Total",null,null,null,null,all.Sum(x=>x.Calculated),all.Sum(x=>x.Paid),all.Sum(x=>x.Recorded),
            all.Sum(x=>x.Earned),all.Sum(x=>x.Unpaid),all.Sum(x=>x.Accrued)));
        return Write([12,18,16,7,12,12,10,12,12,12,12], rows);
    }

    public byte[] Outstanding(List<rptFDOutstanding> data, bool byMember)
    {
        List<SheetRow> rows = [Columns("Sl No", "Member No", "Depositor", "Deposit No", "Value date", "Principal OS",
            "Maturity date", "Maturity amount", "Term", "Rate %", "Interest calculated", "Applied to", "Interest paid", "Interest balance")];
        int serial = 0;
        if (byMember)
        {
            foreach (var member in data.GroupBy(d => d.MemberNo).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                AddDetails(member);
                AddTotal($"Member {member.Key} total", member);
            }
        }
        else
        {
            foreach (var scheme in data.GroupBy(d => d.TDScheme_Id))
            {
                rows.Add(Band(scheme.First().TDScheme_Name, 14));
                AddDetails(scheme);
                AddTotal("Scheme total", scheme);
            }
        }
        if (data.Count > 0) AddTotal("Grand total", data);
        return Write([.65, 1, 2.4, 1.3, 1.3, 1.55, 1.3, 1.55, .75, .75, 1.35, 1.3, 1.3, 1.4], rows);

        void AddDetails(IEnumerable<rptFDOutstanding> deposits)
        {
            foreach (var d in deposits.OrderBy(d => d.TD_No, StringComparer.Ordinal).ThenBy(d => d.TD_Id))
                rows.Add(Detail(++serial, d.MemberNo, d.TDH_Name, d.TD_No, d.ValueDate, d.PrincipalOutstanding,
                    d.MaturityDate, d.MaturityAmount, Term(d.PeriodInMonths, d.PeriodInDays), d.RateOfInterest,
                    d.InterestCalculatedAmount, d.InterestAppliedDate, d.InterestPaidAmount, d.InterestCalculatedAmount - d.InterestPaidAmount));
        }
        void AddTotal(string label, IEnumerable<rptFDOutstanding> group) =>
            rows.Add(new([new(label, 5), new(group.Sum(d => d.PrincipalOutstanding)), new(null),
                new(group.Sum(d => d.MaturityAmount)), new(null), new(null), new(group.Sum(d => d.InterestCalculatedAmount)),
                new(null), new(group.Sum(d => d.InterestPaidAmount)), new(group.Sum(d => d.InterestCalculatedAmount - d.InterestPaidAmount))], Emphasis: true));
    }

    public byte[] Register(List<rptTermDepositRegister> data, DateTime start, bool recurring, Func<string?, byte[]?> readPhoto)
    {
        List<SheetRow> rows = [];
        List<int> breaks = [];
        foreach (var deposit in data.GroupBy(d => d.TD_Id))
        {
            var d = deposit.First();
            breaks.Add(rows.Count);
            rows.Add(Band($"{d.TDScheme_Name} · {d.TD_No} · {d.MemberNo} · {d.TDH_Name}", 8) with { Header = true });
            if (format == "pdf" && readPhoto(d.memberphoto) is { Length: > 0 } photo)
                rows.Add(new([new("Member photo", 2), new(null, 6, Image: photo)]));
            Pair("Member", d.MemberName, "Value date", d.ValueDate);
            Pair("Father’s name", d.FatherName, "Maturity date", d.MaturityDate);
            Pair("Age", d.TDH_Age, "Term", Term(d.PeriodInMonths, d.PeriodInDays));
            Pair("Address", string.Join(", ", new[] { d.PerAdd1, d.PerAdd2, d.PerAdd3 }.Where(s => !string.IsNullOrWhiteSpace(s))), "Rate %", d.RateOfInterest);
            Pair("Mobile", d.MobileNo, recurring ? "Instalment" : "Deposit amount", d.DepositAmount);
            Pair("Nominee 1", Nominee(d.Nominee1Name, d.Nominee1Age, d.Nominee1Relationship), "Maturity amount", d.MaturityAmount);
            Pair("Nominee 2", Nominee(d.Nominee2Name, d.Nominee2Age, d.Nominee2Relationship), "Interest payable", Frequency(d.InterestPayableFrequency));
            Pair("PAN", d.PANNo, "Previous deposit", d.RenewalTD_No);
            var aadhaar = d.AadharNo?.Trim();
            Pair("Aadhaar", aadhaar?.Length >= 4 ? "XXXX XXXX " + aadhaar[^4..] : null, "Smart card", d.SmartCardNo);
            rows.Add(Columns("Posting", "Receipts", "Principal paid", "Principal balance", "Interest calc.", "Interest paid",
                recurring ? "Penal calc." : "Interest applied to", recurring ? "Penal received" : "Interest balance"));
            double principal = 0, interest = 0;
            foreach (var t in deposit)
            {
                principal += t.DepositReceiptAmount - t.DepositPaidAmount;
                interest += t.InterestCalculatedAmount - t.InterestPaidAmount;
                rows.Add(Detail(t.Trn_Date < start.Date ? "Brought forward" : t.Trn_Date, t.DepositReceiptAmount, t.DepositPaidAmount,
                    principal, t.InterestCalculatedAmount, t.InterestPaidAmount, recurring ? t.PenalCalculatedAmount : t.InterestAppliedDate,
                    recurring ? t.PenalReceivedAmount : interest));
            }
            rows.Add(Total("Total", deposit.Sum(t => t.DepositReceiptAmount), deposit.Sum(t => t.DepositPaidAmount), principal,
                deposit.Sum(t => t.InterestCalculatedAmount), deposit.Sum(t => t.InterestPaidAmount),
                recurring ? deposit.Sum(t => t.PenalCalculatedAmount) : null, recurring ? deposit.Sum(t => t.PenalReceivedAmount) : interest));
        }
        if (rows.Count == 0) rows.Add(Band("No records for this selection.", 8));
        return Write([1.3, 1, 1, 1.2, 1, 1, 1.2, 1.2], rows, breaks);

        void Pair(string left, object? value, string right, object? other) =>
            rows.Add(new([new(left, 1), new(value, 3), new(right, 2), new(other, 2)]));
    }

    private static string Frequency(int months) => months switch {
        0 => "On maturity", 1 => "Monthly", 3 => "Quarterly", 6 => "Half yearly", 12 => "Annual", _ => $"{months} months"
    };

    private static string? Nominee(string? name, int age, string? relation) => string.IsNullOrWhiteSpace(name) ? null :
        string.Join(", ", new[] { name, age > 0 ? $"age {age}" : null, relation }.Where(x => !string.IsNullOrWhiteSpace(x)));

    public byte[] Payable(List<rptTermDepositPayable> data)
    {
        List<SheetRow> rows = [Columns("Sl No", "Deposit No", "Value date", "Maturity date", "Depositor", "Principal received",
            "Rate %", "Interest calculated", "Term", "Interest paid", "Interest payable", "Total payable")];
        int serial = 0;
        foreach (var group in data.GroupBy(d => d.TDScheme_Id))
        {
            rows.Add(Band(group.First().TDScheme_Name, 12));
            foreach (var d in group)
                rows.Add(Detail(++serial, d.TD_No, d.ValueDate, d.MaturityDate, d.TDH_Name, d.DepositReceiptAmount, d.RateOfInterest,
                    d.InterestCalculatedAmount, Term(d.PeriodInMonths, d.PeriodInDays), d.InterestPaidAmount, d.IntPayable, d.TotalPayable));
            AddTotal("Scheme total", group);
        }
        if (data.Count > 0) AddTotal("Grand total", data);
        return Write([.6, 1.2, 1.2, 1.2, 2.3, 1.5, .7, 1.4, .75, 1.3, 1.35, 1.5], rows);

        void AddTotal(string label, IEnumerable<rptTermDepositPayable> group) => rows.Add(new([new(label, 5),
            new(group.Sum(d => d.DepositReceiptAmount)), new(null), new(group.Sum(d => d.InterestCalculatedAmount)),
            new(null), new(group.Sum(d => d.InterestPaidAmount)), new(group.Sum(d => d.IntPayable)), new(group.Sum(d => d.TotalPayable))], Emphasis: true));
    }

    public byte[] Received(List<rptTDNewBetweenDates> data)
    {
        List<SheetRow> rows = [Columns("Sl No", "Depositor", "Bond No", "Opened", "Value date", "Amount", "Rate %", "Term",
            "Maturity amount", "Maturity date", "Interest payable")];
        int serial = 0;
        foreach (var group in data.GroupBy(d => d.TDScheme_Id))
        {
            rows.Add(Band(group.First().TDScheme_Name, 11));
            foreach (var d in group)
                rows.Add(Detail(++serial, d.TDH_Name, d.TD_No, d.AccountOpenDate, d.ValueDate, d.DepositAmount, d.RateOfInterest,
                    Term(d.PeriodInMonths, d.PeriodInDays), d.MaturityAmount, d.MaturityDate, Frequency(d.InterestPayableFrequency)));
            AddTotal("Scheme total", group);
        }
        if (data.Count > 0) AddTotal("Grand total", data);
        return Write([.6, 2.4, 1.2, 1.2, 1.2, 1.4, .8, .8, 1.5, 1.2, 1.4], rows);
        void AddTotal(string label, IEnumerable<rptTDNewBetweenDates> group) =>
            rows.Add(new([new(label, 5), new(group.Sum(d => d.DepositAmount)), new(null, 5)], Emphasis: true));
    }

    public byte[] Bonds(List<rptFDBond> bonds, params string?[] signatures)
    {
        List<SheetRow> rows = [];
        List<int> breaks = [];
        foreach (var b in bonds)
        {
            breaks.Add(rows.Count);
            rows.Add(Band($"{b.TDScheme_Name} · Bond {b.TD_No}", 4) with { Header = true });
            rows.Add(Detail("Depositor", b.TDH_Name, "Member No", b.MemberNo));
            rows.Add(Detail("Member", b.MemberName, "Voucher / receipt No", b.Voc_No ?? b.Voc_Rpt_No));
            rows.Add(Detail("Address", b.Address?.Trim(' ', ','), "Mobile", b.MobileNo));
            rows.Add(Detail("Opening date", b.AccountOpenDate, "Value date", b.ValueDate));
            rows.Add(Detail("Deposit amount", b.DepositAmount, "Rate per annum (%)", b.RateOfInterest * 100));
            rows.Add(new([new("Amount in words"), new(b.RsInWords, 3)]));
            rows.Add(Detail("Term", Term(b.PeriodInMonths, b.PeriodInDays), "Interest payable", b.TDFrequency));
            rows.Add(Total("Maturity date", b.MaturityDate, "Maturity amount", b.MaturityAmount));
            rows.Add(Detail("Mode of operation", b.ModeOfOperationString, "Previous bond", b.RenewalTD_No));
            rows.Add(Detail("Nominee 1", Nominee(b.Nominee1Name, b.Nominee1Age, b.Nominee1Relationship),
                "Nominee 2", Nominee(b.Nominee2Name, b.Nominee2Age, b.Nominee2Relationship)));
            var signatories = signatures.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            if (signatories.Length > 0)
            {
                rows.Add(Band($"For {society}", 4));
                rows.Add(new(signatories.Select((s, i) => new SheetCell(s, i == 0 ? 5 - signatories.Length : 1)).ToList()));
            }
        }
        return Write([1, 1.9, 1.1, 1.4], rows, breaks);
    }

    public byte[] Refunds(List<rptTDRefundBetweenDates> data)
    {
        List<SheetRow> rows = [Columns("Sl No", "Date", "Bond No", "Scheme", "Member No", "Member name", "Refund amount")];
        int serial = 0;
        foreach (var d in data)
            rows.Add(Detail(++serial, d.Trn_Date, d.TD_No, d.TDScheme_Name, d.MemberNo, d.MemberName, d.DepositPaidAmount));
        if (data.Count > 0) rows.Add(new([new("Total refund amount", 6), new(data.Sum(d => d.DepositPaidAmount))], Emphasis: true));
        return Write([.6, 1.2, 1.2, 1.8, 1, 2.3, 1.4], rows);
    }
}
