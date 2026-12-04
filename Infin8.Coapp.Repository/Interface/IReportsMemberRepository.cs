using Infin8.Coapp.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public interface IReportsMemberRepository
    {
        Task<List<rptMemberTrn>> GetRptMemberTrn(DateTime fromDate, DateTime toDate, int trnType,string brCode);
        Task<List<rptMemberTrn>> GetRptMemberTrnNew(DateTime fromDate, DateTime toDate, int trnType, string brCode);
        Task<List<rptMemberTrn>> GetRptMemberTrnOS(DateTime toDate, int trnType, string brCode);
        /// <summary>Members whose number lies in [fromMemNo, toMemNo], for the personal register (report 84).</summary>
        Task<List<PersonalRegisterMember>> GetRegisterMembersAsync(string fromMemNo, string toMemNo, string brCode);
        Task<List<PersonalRegisterMember>> GetRegisterMembersByIdAsync(IEnumerable<decimal> memIds, string brCode);
        /// <summary>Every movement of the members up to toDate: share capital, dues by/to, loans, deposits, RDs.</summary>
        Task<List<PersonalRegisterMovement>> GetRegisterMovementsAsync(IEnumerable<decimal> memIds, DateTime toDate, string brCode);
        /// <summary>Share capital balance (Trn_Type 3, the share capital ledger) per member as on a date.</summary>
        Task<Dictionary<decimal, double>> GetShareCapitalBalancesAsync(IEnumerable<decimal> memIds, decimal shareCapitalLedId, DateTime asOnDate, string brCode);
        /// <summary>loan_trn sums per loan of the members as on a date (valid, not deleted), for report 85's loan position.</summary>
        Task<List<PersonalRegisterLoanTotals>> GetRegisterLoanTotalsAsync(IEnumerable<decimal> memIds, DateTime asOnDate, string brCode);
        /// <summary>Members (not deleted) whose surety is one of the given members.</summary>
        Task<List<PersonalRegisterMember>> GetRegisterDependantsAsync(IEnumerable<decimal> suretyIds, string brCode);
        Task<List<rptMemberCancellation>> GetMemberCancellation(DateTime fromDate, DateTime toDate, string brCode);
        /// <summary>Every valid line of the cancellation vouchers in the period, with Settlement and cheque details (report 9 PDF / Excel).</summary>
        Task<List<rptMemberCancellation>> GetMemberCancellationVouchersAsync(DateTime fromDate, DateTime toDate, string brCode);
        Task<List<rptMemberList>> GetMemberList(DateTime asOnDate, List<int> memberTypeList, int memberStatus, string brCode);
        /// <summary>Particulars of the members numbered fromMemNo..toMemNo, in member number order (report 11).</summary>
        Task<List<rptMemberRegister>> GetMemberRegisterMembersAsync(string fromMemNo, string toMemNo, string brCode);
        /// <summary>Valid share-capital movements (Trn_Type 3) of the members, oldest first.</summary>
        Task<List<MemberRegisterTrn>> GetMemberRegisterTransactionsAsync(IEnumerable<decimal> memIds, string brCode);
        Task<List<rptMemberVoutersList>> GetMemberVoutersList(DateTime asOnDate, List<int> memberTypeList, List<int> memberStatusList, int minimumSCBalance, string brCode);
        Task<List<rptMemberVoutersList>> GetMemberAddress(List<int> memberTypeList, int memberStatus, string brCode);
        Task<List<rptMemberNewAdmission>> GetRptNewMembers(DateTime fromDate, DateTime toDate, string brCode);
        Task<List<rptMemberKYC>> GetMemberKYC(decimal memId,string brCode);
    }
}
