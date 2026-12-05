using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic.Interface;

public interface IReportsGBHandler
{
    Task<List<rptDividendTDFWDWorking>> GetDividendWorkingSheet(decimal periodId, string branch);
    Task<List<rptDividendIntOnTDPendingList>> GetDividendPendingList(DateTime asOf, string branch);
    Task<List<rptDividendPaid>> GetDividendPaidList(DateTime from, DateTime to, string branch);
}
