using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
namespace Infin8.Coapp.Repository
{
    /// <summary>Data access for the ECS Loan Sanction page (spec 06 §7.1). Never calls SaveChanges.</summary>
    public interface IEcsLoanSanctionRepository
    {
        // ----- lookups -----
        Task<List<DropdownItem>> GetSchemeItemsAsync(IEnumerable<int> loanTypes, string brCode);
        Task<SuretyLoanSanctionDataVM> GetMemberAsync(string memberNo, DateTime asOn, string brCode);
        Task<List<SanctionMemberMatch>> SearchMembersAsync(string term, string brCode, decimal? suretyFor = null, bool includeClosed = false);
        Task<SuretyLoanSanctionDataVM> GetMemberByIdAsync(decimal memId, DateTime asOn, string brCode, bool openOnly = false);
        /// <summary>Sets mem_master.dob only when it is empty. False when not found or already set.</summary>
        Task<bool> SetMemberDobAsync(decimal memId, DateTime dob, string brCode);
        /// <summary>Serialises surety assignments of a branch. Call inside a transaction.</summary>
        Task LockSuretyAssignmentAsync(string brCode);
        /// <summary>True when this member may be given to the borrower: valid, not in use and not registered to another active member.</summary>
        Task<bool> IsAssignableSuretyAsync(decimal suretyId, decimal borrowerId, string brCode);
        /// <summary>Sets the registered surety when it is missing or invalid; replaceCurrent also replaces a valid one.</summary>
        Task AssignSuretyAsync(decimal memId, decimal suretyId, bool replaceCurrent, string brCode);
        /// <summary>
        /// Sureties standing for members other than the borrower, on live ECS loans or sanctions awaiting disbursement of
        /// schemes that require a surety (spec 43 §3).
        /// </summary>
        Task<List<EcsSuretyUseVM>> GetSuretyUsesAsync(decimal borrowerId, string brCode);
        Task<EcsPayDetailsVM> GetPayDetailsAsync(decimal memId, string brCode);
        Task<Loan_Schemes?> GetSchemeAsync(long schemeId, string brCode);
        /// <summary>Latest ROI / PI from Loan_Roi_Template (agency "S", Wef ≤ asOn). Null when none.</summary>
        Task<(double roi, double pi)?> GetRoiAsync(long schemeId, DateTime asOn, string brCode);
        Task<List<long>> GetDeductableSchemeIdsAsync(long schemeId, string brCode);

        // ----- checks -----
        Task<bool> ExistsSanctionOnDateAsync(decimal memId, long schemeId, DateTime date, string[] statuses,
            decimal excludeSanctionId, string brCode);
        /// <summary>MAX(loan_master.san_date) for member + scheme (§3.5).</summary>
        Task<DateTime?> GetLastLoanSanctionDateAsync(decimal memId, long schemeId, string brCode);
        Task<List<string>> GetSubsequentTransactionMessagesAsync(decimal sanctionId, string brCode);

        // ----- recoverable sources -----
        Task<(int completed, int recovered)> GetPreviousInstalmentsAsync(decimal memId, long schemeId, DateTime asOn, string brCode);
        Task<List<EcsLoanBalanceVM>> GetLoanBalancesAsync(decimal memId, DateTime asOn, string brCode);
        Task<Dictionary<decimal, string>> GetLedgerNamesAsync(IEnumerable<decimal> ledIds, string brCode);
        Task<double> GetLedgerBalanceAsync(decimal memId, decimal ledId, DateTime asOn, string brCode);
        Task<double> GetDepositBalanceAsync(decimal memId, int dmId, DateTime asOn, string brCode);
        Task<List<DeductableLoanRowVM>> GetDueToRowsAsync(decimal memId, string brCode);
        Task<List<PendingDepositRowVM>> GetPendingDepositsAsync(decimal memId, DateTime asOn, string brCode);
        Task<double> GetCurrentDepositDemandAsync(decimal memId, double basicPay, DateTime calcDate, DateTime demandDate, string brCode);
        /// <summary>Status for a manual row (§3.8): (status, dmId). Status ∈ D, DTo, DBy, MS, G.</summary>
        Task<(string status, int dmId, string? ledName)> ResolveDeductionStatusAsync(decimal ledId, string brCode);

        // ----- list / load / delete / report -----
        Task<List<EcsSanctionListItemVM>> GetSanctionListAsync(EcsSanctionListFilterVM filter, string brCode);
        Task<Loan_Sanction?> GetSanctionHeaderAsync(decimal sanctionId, string brCode);
        Task<List<Loan_Sanction_Trn>> GetSanctionLinesAsync(decimal sanctionId, string brCode);
        Task<Dictionary<decimal, string?>> GetLoanNumbersAsync(IEnumerable<decimal> loanIds, string brCode);
        /// <summary>Marks header + lines + eligibility deleted. No SaveChanges.</summary>
        Task SoftDeleteSanctionAsync(decimal sanctionId, string brCode);
        Task<List<rptOfficeNote>> GetOfficeNoteAsync(decimal sanctionId, string brCode);

        /// <summary>Assigns MAX+1 ids, back-links and adds all three. No SaveChanges — the handler owns the transaction.</summary>
        Task<(decimal sanctionId, int eligId)> AddSanctionAsync(Loan_Eligibility eligibility, Loan_Sanction sanction,
            List<Loan_Sanction_Trn> trnList);
    }
}
