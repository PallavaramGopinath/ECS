using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Repository;

public interface ICatalogueReportRepository
{
    Task<List<PendingMemberAmount>> PendingInterest(DateTime date, string branch);
    Task<List<rptFWDFWS>> FundSharing(decimal period, string branch);
    Task<List<rptLoanOutstandingFactoryWise>> FactoryBalances(DateTime date, int loanType, string branch);
    Task<List<rptLoanReimbursementApplication>> Reimbursements(CatalogueReportRequest request, string branch);
    Task<List<DropdownItem>> Choices(int reportId, DateTime from, DateTime to, int loanType, string branch);
}
