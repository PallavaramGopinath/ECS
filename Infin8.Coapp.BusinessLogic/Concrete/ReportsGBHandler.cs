using Infin8.Coapp.BusinessLogic.Interface;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic.Concrete;

public class ReportsGBHandler(IUnitOfWork work) : IReportsGBHandler
{
    public Task<List<rptDividendTDFWDWorking>> GetDividendWorkingSheet(decimal periodId, string branch) =>
        work.ReportsGB.GetDividendWorkingSheet(periodId, branch);

    public Task<List<rptDividendIntOnTDPendingList>> GetDividendPendingList(DateTime asOf, string branch) =>
        work.ReportsGB.GetDividendPendingList(asOf, branch, byDividendYear: true);

    public Task<List<rptDividendPaid>> GetDividendPaidList(DateTime from, DateTime to, string branch) =>
        work.ReportsGB.GetDividendPaidList(from, to, branch);
}
