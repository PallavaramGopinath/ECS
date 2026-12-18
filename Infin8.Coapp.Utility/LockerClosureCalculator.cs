using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Utility
{
    /// <summary>
    /// Pure rules of Locker Closure, acc 57 (specs/lockers/02-locker-closure.md). Shared by the WASM component and the
    /// server's preview and approval recheck, so both sides always agree. No DB access.
    /// </summary>
    public static class LockerClosureCalculator
    {
        public const double Tolerance = 0.005;
        public const int Cash = 1;
        public const int Adjustment = 2;

        public static bool Near(double a, double b) => Math.Abs(a - b) <= Tolerance;

        public static double R2(double x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);

        /// <summary>§3.2 days from the deposit's value date to the closure date; never negative.</summary>
        public static int InterestDays(DateTime? depositDate, DateTime closureDate) =>
            depositDate.HasValue ? Math.Max(0, (closureDate.Date - depositDate.Value.Date).Days) : 0;

        /// <summary>§3.2 simple interest: principal × ROI × days / 36500, rounded once to a rupee, AwayFromZero.</summary>
        public static double SimpleInterest(double principal, double roi, int days)
        {
            if (principal <= 0 || roi <= 0 || days <= 0) return 0;
            decimal x = (decimal)principal * (decimal)roi * days / 36500m;
            return (double)Math.Round(x, 0, MidpointRounding.AwayFromZero);
        }

        /// <summary>§3 fills the figures of <paramref name="b"/> from its inputs.</summary>
        public static void Compute(LockerClosureBalanceDto b)
        {
            bool hasDeposit = b.DepositId != 0;
            b.DepositRefundAmount = hasDeposit ? R2(b.DepositReceived - b.DepositPaid) : 0;
            b.InterestDays = hasDeposit ? InterestDays(b.DepositDate, b.ClosureDate) : 0;
            b.InterestEarned = hasDeposit ? SimpleInterest(b.DepositRefundAmount, b.InterestRate, b.InterestDays) : 0;
            b.InterestToCalculate = hasDeposit ? R2(b.InterestEarned - b.InterestCalculatedBefore) : 0;
            b.InterestPayable = hasDeposit ? R2(Math.Max(0, b.InterestEarned - b.InterestPaidBefore)) : 0;
            b.RentDue = R2(Math.Max(0, b.RentReceivable - b.RentReceived));
            b.NetAmount = R2(b.DepositRefundAmount + b.InterestPayable - b.RentDue);
        }

        /// <summary>§4 the staging line: a payment of the net, or a receipt of the shortfall when rent due exceeds the refund.</summary>
        public static (double Receipt, double Payment) LineAmounts(double netAmount) =>
            netAmount >= 0 ? (0, R2(netAmount)) : (R2(-netAmount), 0);

        /// <summary>§5.1 the first staged figure that no longer matches the recomputed one; null when none changed.</summary>
        public static string? Changed(LockerClosureDto staged, LockerClosureBalanceDto fresh) =>
            staged.DepositId != fresh.DepositId ? "the locker deposit" :
            !Near(staged.DepositRefundAmount, fresh.DepositRefundAmount) ? "the deposit refund" :
            staged.InterestDays != fresh.InterestDays ? "the interest days" :
            !Near(staged.InterestEarned, fresh.InterestEarned) ? "the interest earned" :
            !Near(staged.InterestPayable, fresh.InterestPayable) ? "the interest payable" :
            !Near(staged.RentDue, fresh.RentDue) ? "the rent due" :
            !Near(staged.NetAmount, fresh.NetAmount) ? "the net amount" : null;

        public enum Head { Deposit, Interest, Rent }

        public readonly record struct PostingLine(Head Head, double Receipt, double Payment, int TrnType);

        /// <summary>
        /// §5.3 voucher lines. Deposit and interest are debited (payment column) and the rent due credited (receipt
        /// column). In a cash voucher the rent is met by adjustment, out of the interest first and then the deposit, and
        /// any rent left over is received in cash; so the cash lines net to the staged amount and the adjustment lines
        /// balance among themselves. In an adjustment voucher every line is an adjustment.
        /// </summary>
        public static List<PostingLine> Lines(double deposit, double interest, double rentDue, int trnType)
        {
            var lines = new List<PostingLine>();
            void Add(Head head, double receipt, double payment, int type)
            {
                receipt = R2(receipt);
                payment = R2(payment);
                if (receipt > 0 || payment > 0) lines.Add(new PostingLine(head, receipt, payment, type));
            }

            if (trnType != Cash)
            {
                Add(Head.Deposit, 0, deposit, trnType);
                Add(Head.Interest, 0, interest, trnType);
                Add(Head.Rent, rentDue, 0, trnType);
                return lines;
            }

            double fromInterest = R2(Math.Min(rentDue, interest));
            double fromDeposit = R2(Math.Min(rentDue - fromInterest, deposit));
            double inCash = R2(rentDue - fromInterest - fromDeposit);
            Add(Head.Deposit, 0, fromDeposit, Adjustment);
            Add(Head.Deposit, 0, deposit - fromDeposit, Cash);
            Add(Head.Interest, 0, fromInterest, Adjustment);
            Add(Head.Interest, 0, interest - fromInterest, Cash);
            Add(Head.Rent, rentDue - inCash, 0, Adjustment);
            Add(Head.Rent, inCash, 0, Cash);
            return lines;
        }
    }
}
