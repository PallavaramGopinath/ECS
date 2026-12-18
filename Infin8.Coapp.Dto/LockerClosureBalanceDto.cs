using System;

namespace Infin8.Coapp.Dto
{
    /// <summary>
    /// One active allotment of a member, with its closure figures as on <see cref="ClosureDate"/>
    /// (specs/lockers/02-locker-closure.md §3). The inputs are read from the database; the outputs come from
    /// <c>Utility/LockerClosureCalculator</c>.
    /// </summary>
    public class LockerClosureBalanceDto
    {
        public decimal AllotmentId { get; set; }
        public decimal LockerId { get; set; }
        public string? LockerNumber { get; set; }
        public string? SizeName { get; set; }
        public DateTime AllotmentDate { get; set; }
        public DateTime ClosureDate { get; set; }

        // --- deposit (inputs) ---
        public decimal DepositId { get; set; }
        public string? DepositNo { get; set; }
        public DateTime? DepositDate { get; set; }
        public double InterestRate { get; set; }
        public double DepositReceived { get; set; }
        public double DepositPaid { get; set; }
        public double InterestCalculatedBefore { get; set; }
        public double InterestPaidBefore { get; set; }

        // --- rent (inputs) ---
        public double RentAmount { get; set; }
        public double RentReceivable { get; set; }
        public double RentReceived { get; set; }

        // --- figures (outputs) ---
        public double DepositRefundAmount { get; set; }
        public int InterestDays { get; set; }
        public double InterestEarned { get; set; }
        /// <summary>The interest to book on the closing TD row: earned less what earlier rows calculated.</summary>
        public double InterestToCalculate { get; set; }
        public double InterestPayable { get; set; }
        public double RentDue { get; set; }
        public double NetAmount { get; set; }

        /// <summary>Why this allotment cannot be closed now; null when it can.</summary>
        public string? Block { get; set; }
    }
}
