using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Repository;

public interface ICatalogueReportRepository
{
    Task<List<MemberJewelBalance>> MemberJewelBalances(DateTime asOf, string branch, decimal minimum);
    Task<List<PendingMemberAmount>> PendingInterest(DateTime date, string branch);
    Task<List<rptFWDFWS>> FundSharing(decimal period, string branch);
    Task<List<rptLoanOutstandingFactoryWise>> FactoryBalances(CatalogueReportRequest request, string branch);
    Task<List<rptLoanDisbursementRegister>> DisbursementRegister(CatalogueReportRequest request, string branch);
    Task<List<rptLoanReimbursement>> ReimbursementStatement(CatalogueReportRequest request, string branch);
    Task<List<rptLoanReimbursementApplication>> Reimbursements(CatalogueReportRequest request, string branch);
    Task<List<DropdownItem>> Choices(int reportId, DateTime from, DateTime to, int loanType, string branch);
}
