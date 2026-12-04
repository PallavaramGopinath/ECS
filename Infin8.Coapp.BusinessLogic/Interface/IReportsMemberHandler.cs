using Infin8.Coapp.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface IReportsMemberHandler
    {
        Task<List<rptMemberTrn>> GetRptMemberTrn(DateTime fromDate, DateTime toDate, int trnType, string brCode);
        Task<List<rptMemberTrn>> GetRptMemberTrnNew(DateTime fromDate, DateTime toDate, int trnType, string brCode);
        Task<List<rptMemberTrn>> GetRptMemberTrnOS(DateTime toDate, int trnType, string brCode);
        Task<List<rptMemberCancellation>> GetMemberCancellation(DateTime fromDate, DateTime toDate, string brCode);
        /// <summary>Every valid line of the cancellation vouchers in the period, with Settlement and cheque details (report 9 PDF / Excel).</summary>
        Task<List<rptMemberCancellation>> GetMemberCancellationVouchersAsync(DateTime fromDate, DateTime toDate, string brCode);
        Task<List<rptMemberList>> GetMemberList(DateTime asOnDate, List<int> memberTypeList, int memberStatus, string brCode);
        /// <summary>Member register rows (report 11) for members numbered fromMemNo..toMemNo, with running balances.</summary>
        Task<List<rptMemberRegister>> GetMemberRegisterAsync(string fromMemNo, string toMemNo, string brCode);
        Task<List<rptMemberVoutersList>> GetMemberVoutersList(DateTime asOnDate, List<int> memberTypeList, List<int> memberStatusList, int minimumSCBalance, string brCode);
        Task<List<rptMemberVoutersList>> GetMemberAddress(List<int> memberTypeList, int memberStatus, string brCode);
        Task<List<rptMemberNewAdmission>> GetRptNewMembers(DateTime fromDate, DateTime toDate, string brCode);
        //Task<List<rptMemberKYC>> GetMemberKYC(decimal memId);
        Task<byte[]> GetShareCapitalToPrintAsBytes(string datasetName, DateTime fromDate, DateTime toDate, int trnType, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetMemberTrnOSToPrintAsBytes(string datasetName,  DateTime toDate, int trnType, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetMemberListToPrintAsBytes(string datasetName, DateTime asOnDate, List<int> memberTypeList, int memberStatus, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetMemberVoutersListToPrintAsBytes(string datasetName, DateTime asOnDate, List<int> memberTypeList, int memberStatus, int minimumSCBalance, string brCode, FileStream reportStream, Dictionary<string, string> parameters);

        /// <summary>Personal register lines for members numbered fromMemNo..toMemNo between two dates (report 84).</summary>
        Task<List<rptPersonalRegister>> GetPersonalRegisterAsync(string fromMemNo, string toMemNo, DateTime fromDate, DateTime toDate, string brCode);
        Task<byte[]> GetPersonalRegisterToPrintAsBytes(string datasetName, string fromMemNo, string toMemNo, DateTime fromDate, DateTime toDate, string brCode, FileStream reportStream);
        /// <summary>The same register as a statement per member, for Print PDF and Download Excel (report 84).</summary>
        Task<PersonalRegisterStatement> GetPersonalRegisterStatementAsync(string fromMemNo, string toMemNo, DateTime fromDate, DateTime toDate, string brCode);
        /// <summary>Report 85: the same statement plus the loan position of the member, the surety and the members it stands surety for.</summary>
        Task<PersonalRegisterStatement> GetPersonalRegisterSocietyStatementAsync(string fromMemNo, string toMemNo, DateTime fromDate, DateTime toDate, string brCode);
        Task<byte[]> GetMemberAddressToPrintAsBytes(string datasetName, List<int> memberTypeList, int memberStatus, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetMemberCancellationToPrintAsBytes(string datasetName, DateTime fromDate, DateTime toDate, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetNewMembersToPrintAsBytes(string datasetName, DateTime fromDate, DateTime toDate, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
        Task<byte[]> GetMemberKYCToPrintAsBytes(string datasetName, decimal memId, string brCode, FileStream reportStream, Dictionary<string, string> parameters);
    }
}
