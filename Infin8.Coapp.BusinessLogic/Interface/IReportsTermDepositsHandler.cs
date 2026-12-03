using Infin8.Coapp.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface IReportsTermDepositsHandler
    {
        Task<List<DropdownItem>> GetTDNos(string TDSchemeType, DateTime fromDate, DateTime toDate, string brCode);
        Task<List<DropdownItem>> GetTDNos(decimal memId, string TDSchemeType, DateTime fromDate, DateTime toDate, string brCode);
        Task<List<rptTermDepositRegister>> GetTermDepositRegister(List<decimal> TDIdList, DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode);
        Task<List<rptFDOutstanding>> GetTermDepositOutstanding(DateTime asOnDate, string TDSchemeType, string brCode);
        Task<List<rptFDOutstanding>> GetTermDepositOutstandingIndividual(decimal memId, DateTime asOnDate, string TDSchemeType, string brCode);
        Task<List<rptTermDepositPayable>> GetTermDepositPayable(DateTime asOnDate, string tdSchemeType, string brCode);
        Task<List<rptTermDepositPayable>> GetTermDepositMaturityPayable(DateTime asOnDate, string tdSchemeType, string brCode);

        //Task<rptFDBond> GetFDBondPreprinted(decimal vocId);
        Task<List<rptTDNewBetweenDates>> GetTermDepositrReceivedDuringPeriod(DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode);
        Task<List<rptTDRefundBetweenDates>> GetFDRefundBetweenDated(DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode);
    }
}
