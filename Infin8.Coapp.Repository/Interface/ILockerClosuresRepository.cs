using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository
{
    /// <summary>The locker deposit TD of an allotment, as read for a closure (specs/lockers/02-locker-closure.md §3).</summary>
    public record LockerClosureDeposit(decimal TdId, string? TdNo, decimal MemId, long SchemeId, DateTime ValueDate, double Roi,
        bool Closed, bool Deleted, bool Lien, double Received, double Paid, double InterestCalculated, double InterestPaid);

    /// <summary>A pending (I/M) staging line of the branch: its staging id and JSON.</summary>
    public record PendingStagingLine(decimal StagingId, string Data);

    public interface ILockerClosuresRepository
    {
        /// <summary>The member's Active allotments with locker, size and rent sums; deposit fields are left to the caller.</summary>
        Task<List<LockerClosureBalanceDto>> GetActiveAllotmentsAsync(decimal memId, string brCode);

        Task<Dictionary<decimal, LockerClosureDeposit>> GetDepositsAsync(IEnumerable<decimal> tdIds, string brCode);

        /// <summary>Pending (I/M on detail and master) lines of account <paramref name="accId"/> in the branch.</summary>
        Task<List<PendingStagingLine>> GetPendingLinesAsync(int accId, string brCode);

        /// <summary>The member already has a Closed allotment of the locker.</summary>
        Task<bool> HasClosedAllotmentAsync(decimal memId, decimal lockerId, string brCode);

        /// <summary>
        /// True while <c>locker_allotments</c> still has the unique key (customer_id, locker_id, status), which allows one
        /// Closed row per member and locker. specs/lockers/04-locker-reclosure.sql drops it.
        /// </summary>
        Task<bool> OneClosedAllotmentRuleAppliesAsync();

        /// <summary>Another Active allotment of the locker exists besides <paramref name="allotmentId"/>.</summary>
        Task<bool> OtherActiveAllotmentExistsAsync(decimal lockerId, decimal allotmentId, string brCode);

        /// <summary><c>locker_allotments.status</c>, read without loading the row; null when not found in the branch.</summary>
        Task<string?> GetAllotmentStatusAsync(decimal allotmentId, string brCode);

        /// <summary>Tracked, for closing at approval.</summary>
        Task<Locker_Allotments?> GetAllotmentAsync(decimal allotmentId, string brCode);

        /// <summary>Tracked, for closing at approval.</summary>
        Task<TermDeposit_Master?> GetTermDepositAsync(decimal tdId, string brCode);

        /// <summary>
        /// Deposit and interest ledgers of the TD's own scheme; null when the scheme is missing. Not filtered by branch:
        /// <c>tdscheme_id</c> is the table's key, and allotment (acc 55) may use the shared scheme 60001 for a branch
        /// without a locker scheme of its own (specs/lockers/03-ecs-locker-setup.md).
        /// </summary>
        Task<(decimal LedId, decimal IntLedId)?> GetSchemeLedgersAsync(long schemeId);

        /// <summary>Adds the closure with the next id (MAX + 1, counting rows added but not saved). Does not save.</summary>
        Task AddLockerClosureAsync(Locker_Closures closure);
    }
}
