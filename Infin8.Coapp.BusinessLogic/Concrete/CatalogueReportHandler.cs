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
        var interest = await work.CatalogueReports.PendingInterest(date, branch);
        return dividend.Select(d => new PendingMemberAmount(d.MemberNo, d.MemberName, d.PendingYear ?? "", d.PendingAmt, 0))
            .Concat(interest).GroupBy(d => new { d.MemberNo, d.MemberName, d.Period })
            .Select(g => new PendingMemberAmount(g.Key.MemberNo, g.Key.MemberName, g.Key.Period, g.Sum(d => d.Dividend), g.Sum(d => d.Interest)))
            .OrderBy(d => d.MemberNo).ThenBy(d => d.Period).ToList();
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
        return r.ReportId == 20 ? rows.Where(l => l.Prl_OD > 0 || l.Int_Bal > 0 || l.IOD_Bal > 0 || l.PI_Bal > 0).ToList() : rows;
    }
}
