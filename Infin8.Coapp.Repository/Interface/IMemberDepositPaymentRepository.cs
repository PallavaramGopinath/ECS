using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository;

public interface IMemberDepositPaymentRepository
{
    Task LockAsync(string branch);
    Task<Business_Day?> GetBusinessDayAsync(string branch);
    Task<mem_master?> GetMemberAsync(decimal memberId, string branch, bool update = false);
    Task<bool> HasPendingAsync(decimal memberId, string branch, decimal excludingStagingId);
    Task<bool> HasPendingCancellationAsync(decimal memberId, string branch);
    Task<bool> HasApprovedAsync(decimal memberId, string branch);
    Task<MemberDepositPaymentArchive?> GetArchivedSettlementAsync(decimal stagingId, string branch);
    Task<List<MemberDepositPaymentHistoryItem>> GetHistoryAsync(string branch, DateTime date);
    Task<bool> IsSettlementAsync(decimal stagingId, string branch);
    Task<(Staging_Master? Master, Staging_Details? Detail, List<Staging_Details> Adjustments)> GetSettlementAsync(decimal stagingId, string branch);
    Task<MemberSettlementData> LoadAsync(decimal memberId, string branch, DateTime date);
    Task<MemberSettlementTermData> GetTermDepositsAsync(decimal memberId, string branch, DateTime date);
    Task<List<Loan_Master>> GetLoanAccountsAsync(decimal memberId, string branch, DateTime date);
    Task<List<SBCA_Master>> GetSavingsAccountsAsync(decimal memberId, string branch);
    Task<bool> AreLedgersActiveAsync(string branch, decimal[] ids);
    Task<AdjustmentAccount?> GetAdjustmentAccountAsync(string branch, Staging_Details row);
    void RemoveDetail(Staging_Details detail);
    Task AddDetailsAsync(Staging_Details detail);
    Task AddMemberRowsAsync(List<Mem_Trn> rows, string branch);
}

public sealed record AdjustmentAccount(string Name, string Status, byte MemberTransactionType = 0);

public sealed record MemberDepositPaymentArchive(string? Data, decimal? VoucherId);

public sealed record MemberSettlementData(
    List<Mem_Trn> LedgerRows,
    List<Mem_Payable_Master> DividendPeriods,
    List<Deposit_Trn> DepositRows,
    List<Deposit_Masters> DepositTypes,
    List<Deposit_Roi_Templates> Rates,
    List<SBCA_Schemes> SavingsSchemes,
    List<Mem_Payable_Master> SavingsRates,
    List<Map_SuspenseAccounts> Suspense,
    List<MemberSettlementBank> Banks,
    HashSet<decimal> Ledgers,
    List<string> Guarantees,
    HashSet<decimal> SecuredLoans);

public sealed record MemberSettlementTermAccount(TermDeposit_Master Account, int Holders, bool IsHolder);
public sealed record MemberSettlementTermData(List<MemberSettlementTermAccount> Accounts, List<TermDeposit_Schemes> Schemes,
    List<TermDeposit_Trn> Rows, List<TermDeposit_Roi_Template> Rates, List<TermDeposit_FcTemplate> Foreclosure,
    HashSet<decimal> FutureAccountIds, HashSet<decimal> LienIds);
