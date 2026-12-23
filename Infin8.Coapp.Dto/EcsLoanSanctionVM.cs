namespace Infin8.Coapp.Dto
{
    public record SanctionMemberMatch(decimal MemId, string? MemberNo, string? PerNo, string? MemberName, string? FatherName)
    {
        public const int ResultLimit = 50;
    }

    /// <summary>Another member's live loan (LoanNo) or pending sanction (SanctionId) that a surety stands for (spec 43 §3).</summary>
    public record EcsSuretyUseVM(decimal SuretyId, decimal BorrowerId, string? BorrowerNo, string? BorrowerName,
        string? LoanNo, decimal? SanctionId);

    /// <summary>A scheme-selection warning (spec 06 §3.4 / §3.5).</summary>
    public class SanctionWarningVM
    {
        /// <summary>DUPLICATE | ALREADY_SAVED | STIPULATED_PERIOD | ROI_NOT_FOUND | NOT_ECS | NO_SERVICE | PERIOD_REDUCED | DORMANT</summary>
        public string Code { get; set; } = "";
        public bool Blocking { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>Date of birth entered on the sanction page for a member whose mem_master.dob is empty.</summary>
    public class EcsMemberDobVM
    {
        public decimal MemId { get; set; }
        public DateTime DateOfBirth { get; set; }
    }

    /// <summary>Optional payroll prefill of the pay details (latest Pay_Slip).</summary>
    public class EcsPayDetailsVM
    {
        public bool Found { get; set; }
        public double BasicPay { get; set; }
        public double GrossPay { get; set; }
        public double SocietyDeduction { get; set; }
        public double TotalDeductions { get; set; }
    }

    /// <summary>Request for <c>GetRecoverables</c>.</summary>
    public class EcsRecoverablesRequestVM
    {
        public List<EcsShareCapitalRecoveryChoiceVM> ShareCapitalChoices { get; set; } = new();
        /// <summary>Null: default principal deductions; empty: no principal selected for recovery.</summary>
        public List<EcsPrincipalRecoveryVM>? PrincipalRecoveries { get; set; }
        public decimal MemId { get; set; }
        public decimal SuretyMemId { get; set; }
        public long SchemeId { get; set; }
        public double LoanAmount { get; set; }
        public int PeriodOfLoan { get; set; }
        public double Roi { get; set; }
        public double BasicPay { get; set; }
        public DateTime? FirstDueDate { get; set; }
    }

    /// <summary>Surety Details panel: surety's share capital and loans in overdue.</summary>
    public class EcsSuretyDetailsVM
    {
        public double SuretySC { get; set; }
        public List<SuretyLoanOverdueVM> SuretyOverdues { get; set; } = new();
    }

    /// <summary>Everything the Loan Details / Recoverables / Non-Deductable / Pending Deposits tabs need.</summary>
    public class EcsRecoverablesVM
    {
        public bool Success { get; set; } = true;
        public string? Message { get; set; }

        public List<DeductableLoanRowVM> Recoverables { get; set; } = new();
        public List<NonDeductableLoanRowVM> NonDeductable { get; set; } = new();
        public List<PendingDepositRowVM> PendingDeposits { get; set; } = new();
        public List<SuretyLoanOverdueVM> SuretyOverdues { get; set; } = new();

        public double MemberSC { get; set; }
        public double SuretySC { get; set; }
        public double MemberTD { get; set; }
        public double MemberFWD { get; set; }
        public double RequiredSC { get; set; }
        public EcsShareCapitalCalculationVM? ShareCapitalCalculation { get; set; }

        /// <summary>Calculated instalment (§3.2). The page may raise it but not lower it.</summary>
        public int InstalmentAmount { get; set; }
        public int NoOfInstalmentsCompleted { get; set; }
        public int NoOfInstalmentsRecovered { get; set; }

        /// <summary>Σ demand of every non-deductable loan (before any is moved into recoverables).</summary>
        public double ExistingDemand { get; set; }
        public double NonDeductableOS { get; set; }
        public double NonDeductableOSWithinLimit { get; set; }
        public double DepositDemand { get; set; }
    }

    /// <summary>A loan of the member that the selected scheme does NOT deduct automatically.</summary>
    public class NonDeductableLoanRowVM
    {
        public decimal LoanId { get; set; }
        public string? LoanNo { get; set; }
        public long SchemeId { get; set; }
        public string? Purpose { get; set; }
        public double LoanOS { get; set; }
        public double PrlOD { get; set; }
        /// <summary>Booked dues plus fresh accrual through business date minus one.</summary>
        public double IntBal { get; set; }
        public double IntCalc { get; set; }
        public double PICalc { get; set; }
        public double PIBal { get; set; }
        public decimal PrlLedId { get; set; }
        public decimal IntLedId { get; set; }
        public decimal PILedId { get; set; }
        public string? PrlLedName { get; set; }
        public string? IntLedName { get; set; }
        public string? PILedName { get; set; }
        public int LoanSlNo { get; set; }
        public double DemandAmount { get; set; }
        public bool AdoptLoanLimit { get; set; }
        public int MatchSC { get; set; }

        // Editable on the page before "Add to Recovery"
        public double PrlRecovery { get; set; }
        public double IntRecovery { get; set; }
        public double PIRecovery { get; set; }
    }

    /// <summary>A deposit with demand raised but not yet received.</summary>
    public class PendingDepositRowVM
    {
        public int DMId { get; set; }
        public decimal MemId { get; set; }
        public decimal LedId { get; set; }
        public string? LedName { get; set; }
        public double Balance { get; set; }
        public double PendingAmount { get; set; }
        public double CalcAmount { get; set; }
        public double ODAmount { get; set; }
        /// <summary>Editable on the page before "Add to Recovery".</summary>
        public double RecoveryAmount { get; set; }
    }

    /// <summary>Filter for the ECS sanction list.</summary>
    public class EcsSanctionListFilterVM
    {
        /// <summary>Lists disbursed sanctions. The default lists sanctions awaiting disbursement.</summary>
        public bool OnlyDisbursed { get; set; }
        /// <summary>ALL | ID | MEM | DATE</summary>
        public string Mode { get; set; } = "ALL";
        public decimal? SanctionId { get; set; }
        public string? MemberNo { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
    }

    public class EcsSanctionListItemVM
    {
        public decimal LoanSanction_Id { get; set; }
        public decimal Mem_Id { get; set; }
        public decimal SuretyMem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public DateTime? SanctionDate { get; set; }
        public double LoanAmount { get; set; }
        public long Scheme_Id { get; set; }
        public string? SchemeName { get; set; }
        /// <summary>Σ recoverables (loan_sanction.totalreceiptamount) — spec 10 grid.</summary>
        public double TotalReceiptAmount { get; set; }
        public string? SuretyMemberNo { get; set; }
    }

    /// <summary>A saved sanction loaded back for Modify / Delete / Print.</summary>
    public class EcsSanctionDetailVM
    {
        public EcsShareCapitalCalculationVM? ShareCapitalCalculation { get; set; }
        public decimal LoanSanction_Id { get; set; }
        public DateTime? SanctionDate { get; set; }
        public string? Status { get; set; }
        public SuretyLoanSanctionSaveVM Sanction { get; set; } = new();
        public SuretyLoanSanctionDataVM Member { get; set; } = new();
        public List<DeductableLoanRowVM> Recoverables { get; set; } = new();
        public double TotalReceiptAmount { get; set; }
        public string? SchemeName { get; set; }
        /// <summary>The surety recorded on the sanction (may differ from the member's current surety).</summary>
        public string? SuretyMemberNo { get; set; }
        public string? SuretyMemberName { get; set; }
    }

    /// <summary>Server-side user context for writes, taken from claims (never from the body).</summary>
    public class EcsUserContextVM
    {
        public decimal UsrId { get; set; }
        public decimal YrId { get; set; }
        public string BrCode { get; set; } = "";
        public DateTime CurrentDate { get; set; }
        public DateTime YrBeginningDate { get; set; }
        public DateTime YrEndDate { get; set; }
        /// <summary>Role claims of the caller (spec 13a Maker / Checker checks).</summary>
        public List<string> Roles { get; set; } = new();
        public bool IsAdmin => Roles.Any(r => string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Loan balances of a member as summed from Loan_Trn (repository → handler).</summary>
    public class EcsLoanBalanceVM
    {
        public decimal Loan_Id { get; set; }
        public string? Loan_No { get; set; }
        public long Scheme_Id { get; set; }
        public string? Scheme_Name { get; set; }
        public int Loan_Type { get; set; }
        public decimal PrlLed_Id { get; set; }
        public decimal IntLed_Id { get; set; }
        public decimal PILed_Id { get; set; }
        public double San_Amt { get; set; }
        public double Pi { get; set; }
        public int PI_Application { get; set; }
        public double IntCalc { get; set; }
        public double PICalc { get; set; }
        public double Roi { get; set; }
        public double Inst_Amt { get; set; }
        public int Int_Application { get; set; }
        public int AdoptLoanLimit { get; set; }
        public int MatchShareCapital { get; set; }
        public double PrlOS { get; set; }
        public double PrlOD { get; set; }
        public double IntOS { get; set; }
        public double PIBal { get; set; }
        public int MaxTrnSlNo { get; set; }
    }

    /// <summary>
    /// Saved Office Note content (spec 06 §9), shared by HTML printing and PDF/Excel exports.
    /// </summary>
    public class OfficeNoteVM
    {
        public EcsShareCapitalCalculationVM? ShareCapitalCalculation { get; set; }
        public string? SocietyName { get; set; }
        public string? ReportHeader { get; set; }
        public string? Notes { get; set; }
        public string? FirstSignature { get; set; }
        public string? SecondSignature { get; set; }
        public string? ThirdSignature { get; set; }
        public List<rptOfficeNote> Lines { get; set; } = new();
    }
}
