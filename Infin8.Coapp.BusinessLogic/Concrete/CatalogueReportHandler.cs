using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public sealed class CatalogueReportHandler(IUnitOfWork work)
{
    public Task<List<MemberJewelBalance>> MemberJewelBalances(DateTime asOf, string branch, decimal minimum) =>
        work.CatalogueReports.MemberJewelBalances(asOf, branch, minimum);

    public Task<List<DropdownItem>> Choices(int report, DateTime from, DateTime to, int loanType, string branch) =>
        work.CatalogueReports.Choices(report, from, to, loanType, branch);

    public async Task<List<PendingMemberAmount>> Pending(DateTime date, string branch)
    {
        var dividend = await work.ReportsGB.GetDividendPendingList(date, branch);
        var interest = await PendingInterestAsync(date,branch);
        return dividend.Select(d => new PendingMemberAmount(d.MemberNo, d.MemberName, d.PendingYear ?? "", d.PendingAmt, 0))
            .Concat(interest).GroupBy(d => new { d.MemberNo, d.MemberName, d.Period })
            .Select(g => new PendingMemberAmount(g.Key.MemberNo, g.Key.MemberName, g.Key.Period, g.Sum(d => d.Dividend), g.Sum(d => d.Interest)))
            .OrderBy(d => d.MemberNo).ThenBy(d => d.Period).ToList();
    }

    private async Task<List<PendingMemberAmount>> PendingInterestAsync(DateTime date, string branch)
    {
        var repo = work.DepositInterest;
        var day = DateOnly.FromDateTime(date);
        if (await repo.CutoverAsync(branch,day) == null)
            return await work.CatalogueReports.PendingInterest(date,branch);
        var streams = (await repo.StreamsAsync(branch)).Where(c => c.Product == "D" && c.Opening_Date <= day).ToList();
        var events = (await repo.EventsAsync(branch,streams.Select(c => c.Stream_Id).ToArray(),day)).ToLookup(e => e.Stream_Id);
        var names = await repo.HoldersAsync(branch,streams.Select(c => c.Member_Id).Distinct().ToArray());
        var book = await repo.MembersAsync(branch,date);
        var rows = book.Rows.ToLookup(t => (t.Mem_Id,t.Deposit_Id));
        List<PendingMemberAmount> result = [];
        foreach (var c in streams)
        {
            int id = (int)c.Account_Id;
            var ledger = rows[(c.Member_Id,id)];
            if (ledger.Sum(t => (decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount) == 0) continue;
            var payments = ledger.Where(t => DateOnly.FromDateTime(t.Trn_Date) >= c.Opening_Date)
                .Sum(t => (decimal)t.Interest_Paid_Amount);
            var position = EcsDailyDepositInterest.MemberPosition(c,events[c.Stream_Id],day,payments,[],false);
            if (position.Due <= 0) continue;
            var holder = names[c.Member_Id];
            result.Add(new(holder.memberno,holder.membername,$"{book.Schemes[id].Deposit_Name} through {date:dd-MM-yyyy}",
                0,(double)position.Due));
        }
        return result;
    }

    public Task<List<rptFWDFWS>> Sharing(decimal period, string branch) => work.CatalogueReports.FundSharing(period, branch);
    public Task<List<rptLoanOutstandingFactoryWise>> FactoryBalances(CatalogueReportRequest r, string branch) =>
        work.CatalogueReports.FactoryBalances(r, branch);
    public Task<List<rptLoanDisbursementRegister>> DisbursementRegister(CatalogueReportRequest r, string branch) =>
        work.CatalogueReports.DisbursementRegister(r, branch);
    public Task<List<rptLoanReimbursement>> ReimbursementStatement(CatalogueReportRequest r, string branch) =>
        work.CatalogueReports.ReimbursementStatement(r, branch);
    public Task<List<rptLoanOutstanding>> OtherOutstanding(CatalogueReportRequest r, string branch) =>
        work.ReportsLoan.GetLoanOutstanding(r.To, r.LoanType, branch);
    public Task<List<rptLoanReimbursementApplication>> Applications(CatalogueReportRequest r, string branch) =>
        work.CatalogueReports.Reimbursements(r, branch);
    public async Task<List<rptLoanOutstanding>> Outstanding(CatalogueReportRequest r, string branch)
    {
        var rows = await work.ReportsLoan.GetLoanOutstandingWithAgewise(r.To, r.LoanType, branch);
        if (r.ReportId==20 && r.LoanType==1)
        {
            var byLoan=rows.ToDictionary(x=>x.Loan_Id);
            var interest=await new EcsDepositInterestHandler(work).LoansAsync(branch,DateOnly.FromDateTime(r.To),byLoan.Keys.ToArray());
            foreach (var x in interest)
            {
                if (!byLoan.TryGetValue(x.Account,out var loan)) continue;
                if (!x.Balanced) throw new EcsRecoveryException($"Reconcile loan {x.Account} {x.Head} before printing overdue balances.");
                if (x.Head=="ordinary") loan.Int_Bal=(double)x.Overdue;
                if (x.Head=="penal") loan.PI_Bal=(double)x.Overdue;
            }
        }
        return r.ReportId == 20 ? rows.Where(l => l.Prl_OD > 0 || l.Int_Bal > 0 || l.IOD_Bal > 0 || l.PI_Bal > 0).ToList() : rows;
    }
}
