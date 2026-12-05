using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface IReportsHandler
    {
        Task<List<Reports_Master>> GetLoanReportCatalogue(string branch);
        Task<List<DropdownItem>> GetReportNameList(int grpId,string brCode);

        Task<Reports_Master?> GetAccountReport(int reportId, string branch);
        Task<Reports_Master?> GetMemberReport(int reportId, string branch);
        Task<Reports_Master?> GetGroupReport(int groupId, int reportId, string branch);

        #region Report name and id
        Task<int> GetReportId(string reportName);
        Task<Reports_Master> GetReportNameWithSignature(int reportId);
        Task<Reports_Master> GetReportNameWithSignature(string reportName);
        Task<List<Reports_Master>> GetReportsList();
        #endregion

        #region status
        Task<List<string>> GetStatusForMemberTransaction(decimal vocId,string brCode);
        #endregion

        #region Receipt
        Task<List<rptReceiptAndPaymentAmount>> GetReceiptAndPaymentAmount(decimal vocId,string brCode);
        Task<rptReceiptAndPaymentAmount> GetReceiptAndPaymentAmount2(decimal vocId, string brCode);
        Task<(List<rptReceiptMemberList> receiptData, DateTime? intCalcDate)> GetReceiptData(decimal vocId, string brCode);
        Task<(List<rptReceiptMemberList> receiptData, string chequeDetails)> GetReceiptGeneralData(decimal vocId, string brCode);
        Task<(List<rptPaymentVoucher> paymentData, string chequeDetails)> GetPaymentData(decimal vocId, string brCode);
        Task<string> GetChequeDetailsForReceipt(decimal vocId,string brCode);
        #endregion 

        #region Fixed Deposit
        Task<(List<rptFDPaymentList> fdPaymentList, string chequeDetails)> GetFDPaymentList(decimal vocId);
        Task<rptFDBond> GetFDBondPreprinted(decimal vocId, decimal? depositId = null, string? branch = null);
        Task<List<rptDividendPaymentList>> GetDividendPaymentListAsync(decimal vocId, string brCode);
        Task<List<rptMemberSuspenseBulk>> GetMemberSuspenseBulkAsync(decimal vocId, string brCode);
        Task<List<DropdownItem>> GetFDBondVouchersAsync(DateTime fromDate, DateTime toDate, string brCode, bool useDepositId = false);
        Task<rptFDBond> GetFDBondData(decimal vocId, decimal? depositId = null, string? branch = null);
        #endregion

        #region  Jewel Loan
        Task<List<rptJewelLoanLedger>> GetJewelLoanLedger(decimal vocId);
        #endregion

        #region Create report data as byte[]
        //byte[] CreateLocalReport(string dsName, Stream path, IEnumerable result, Dictionary<string, string> parameterDictionary);
        #endregion
    }
}
