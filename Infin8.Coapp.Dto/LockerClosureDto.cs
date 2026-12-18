using System;

namespace Infin8.Coapp.Dto
{
    /// <summary>
    /// The staged JSON of a Locker Closure line, acc 57 (specs/lockers/02-locker-closure.md). One allotment per line.
    /// The figures are the Maker's preview; approval recomputes them and refuses on any change.
    /// </summary>
    public class LockerClosureDto
    {
        public decimal CustomerId { get; set; }
        public int AccountId { get; set; }
        public int CashOrAdjustment { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerNo { get; set; }
        /// <summary>The closure date: the business day the line was staged on.</summary>
        public DateTime TransactionDate { get; set; }
        public decimal AllotmentId { get; set; }
        public decimal LockerId { get; set; }
        public string? LockerNumber { get; set; }
        /// <summary>The locker deposit's term deposit; 0 when the allotment took no deposit.</summary>
        public decimal DepositId { get; set; }
        public string? DepositNo { get; set; }
        /// <summary>Deposit balance returned: deposit received less deposit already paid on the TD.</summary>
        public double DepositRefundAmount { get; set; }
        public int InterestDays { get; set; }
        /// <summary>Interest the deposit earned from its value date to the closure date.</summary>
        public double InterestEarned { get; set; }
        /// <summary>Interest earned less interest already paid on the TD.</summary>
        public double InterestPayable { get; set; }
        /// <summary>Rent outstanding on the allotment, recovered from the refund.</summary>
        public double RentDue { get; set; }
        /// <summary>Deposit + interest payable − rent due. Positive: paid to the member. Negative: received from the member.</summary>
        public double NetAmount { get; set; }
        public string? Remarks { get; set; }
        public string? BrCode { get; set; }
        public decimal Created_By { get; set; }
        public decimal YrId { get; set; }
    }
}
