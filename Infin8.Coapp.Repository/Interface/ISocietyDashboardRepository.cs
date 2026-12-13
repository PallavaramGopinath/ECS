using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// Read-only aggregates for the society dashboard (/society-dashboard). Every query filters BrCode on every alias,
    /// takes only valid ("V"), non-deleted rows and counts rows dated on or before <c>asOn</c> (the business day).
    /// </summary>
    public interface ISocietyDashboardRepository
    {
        /// <summary>Members (not deleted) counted by member type, member status and expired flag.</summary>
        Task<List<DashboardMemberRow>> GetMemberCountsAsync(string brCode);

        /// <summary>Share capital (mem_trn type 3, receipts − payments) keyed by member type.</summary>
        Task<List<DashboardAmountRow>> GetShareCapitalByTypeAsync(string brCode, DateTime asOn);

        /// <summary>Member Due By (mem_trn type 1) and Due To (type 2) per ledger and member, receipts and payments.</summary>
        Task<List<DashboardMemberLedgerRow>> GetMemberLedgerRowsAsync(string brCode, DateTime asOn);

        /// <summary>One row per loan: its scheme, Σ Disb_Amt and Σ (Disb_Amt − PrlColl_Amt) from loan_trn.</summary>
        Task<List<DashboardLoanRow>> GetLoanBalancesAsync(string brCode, DateTime asOn);

        /// <summary>loan_trn disbursements and collections from <c>from</c> to <c>asOn</c>, by scheme and month.</summary>
        Task<List<DashboardFlowRow>> GetLoanFlowAsync(string brCode, DateTime from, DateTime asOn);

        Task<List<DashboardNameRow>> GetLoanSchemeNamesAsync(string brCode);

        /// <summary>
        /// Posted demands due in [dueFrom, dueTo): members, current demand, total demand and Σ total_collection over the
        /// live, non-stopped mem_demand lines.
        /// </summary>
        Task<List<DashboardDemandRow>> GetDemandRecoveryAsync(string brCode, DateTime dueFrom, DateTime dueTo);

        /// <summary>Pay-office recovery status (mem_demand_status) of the same demands: offices, appropriated, saved.</summary>
        Task<List<DashboardDemandOfficeRow>> GetDemandOfficeStatusAsync(string brCode, DateTime dueFrom, DateTime dueTo);

        /// <summary>Thrift-type deposits: one row per deposit and member, receipts − paid (deposit_trn, active rows).</summary>
        Task<List<DashboardDepositRow>> GetDepositBalancesAsync(string brCode, DateTime asOn);

        Task<List<DashboardNameRow>> GetDepositNamesAsync(string brCode);

        /// <summary>Open term / recurring deposits: one row per account with its scheme, receipts − paid.</summary>
        Task<List<DashboardDepositRow>> GetTermDepositBalancesAsync(string brCode, DateTime asOn);

        Task<List<DashboardNameRow>> GetTermDepositSchemeNamesAsync(string brCode);

        /// <summary>The branch's cash ledger (map_general) and bank ledgers (map_banks), balances left at 0.</summary>
        Task<List<DashboardLedgerBalance>> GetCashAndBankLedgersAsync(string brCode);
    }
}
