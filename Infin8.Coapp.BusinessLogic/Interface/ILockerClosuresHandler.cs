using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>Locker Closure, acc 57 (specs/lockers/02-locker-closure.md).</summary>
    public interface ILockerClosuresHandler
    {
        /// <summary>
        /// §3 the member's Active allotments with their closure figures as on <paramref name="closureDate"/>, each with a
        /// <see cref="LockerClosureBalanceDto.Block"/> when it cannot be closed now. A pending closure line of staging
        /// <paramref name="excludeStagingId"/> (the one being approved) does not block.
        /// </summary>
        Task<List<LockerClosureBalanceDto>> GetClosureBalancesAsync(decimal memId, DateTime closureDate, string brCode,
            decimal excludeStagingId = 0);

        /// <summary>
        /// §5 approval of one acc 57 line inside <c>SaveTransaction</c>'s transaction. Recomputes and throws
        /// <see cref="EcsRecoveryException"/> on any change. Closes the allotment and its deposit TD, adds the closure row and
        /// any rent row, and frees the locker, all without saving; returns the TD row and voucher lines for the caller's lists.
        /// </summary>
        Task<LockerClosurePosting> BuildPostingAsync(LockerClosureDto staged, decimal stagingId, DateTime stagingDate,
            decimal lineMemberId, double lineReceipt, double linePayment, int trnType,
            string brCode, decimal yrId, decimal usrId, decimal vocId, string status);
    }

    public class LockerClosurePosting
    {
        public List<TermDeposit_Trn> TermDepositTrns { get; } = new();
        public List<Fin_Voucher_Trn> VoucherTrns { get; } = new();
    }
}
