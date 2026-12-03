using Infin8.Coapp.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface IReportsLoanHandler
    {
        //Task<List<rptLoanLedger>> GetLoanLedger(List<decimal> loanIdList, DateTime fromDate, DateTime toDate);
        //Task<List<rptLoanOutstanding>> GetLoanOutstandingWithAgewise(DateTime toDate, int loanType);
        //Task<List<rptLoanDCB>> GetLoanDCB(DateTime fromDate, DateTime toDate);
        //Task<List<rptLoanDisbursementHSIS>> GetLoanDisbursement(DateTime fromDate, DateTime toDate, int loanType);
        Task<List<rptLoanLedger>> GetLoanLedger(List<decimal> loanIdList, DateTime fromDate, DateTime toDate, string brCode);
        Task<byte[]> GetLoanLedgerToPrint(string datasetName, List<decimal> loanIdList, DateTime fromDate, DateTime toDate, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<List<DtoLoanNo>> GetMemberLoansAsync(decimal memId, int loanType, string brCode);
        Task<byte[]> GetLoanOutstanding(string datasetName, DateTime toDate, int loanType, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetLoanOutstandingWithAgewise(string datasetName, DateTime toDate, int loanType, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<List<rptLoanDCB>> GetLoanDCB(DateTime fromDate, DateTime toDate, string brCode, int loanType);
        Task<List<rptLoanDisbursementHSIS>> GetLoanDisbursement(DateTime fromDate, DateTime toDate, int loanType, string brCode);
        Task<byte[]> GetLoanDisbursementToPrint(string datasetName, DateTime fromDate, DateTime toDate, int loanType, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
    }
}
