namespace Infin8.Coapp.Dto
{
    /// <summary>
    /// Personal register to members (report 84) as Print PDF and Download Excel draw it: one statement per member
    /// with a summary of accounts, month-wise receipts and payments, and the account ledgers. Built by
    /// PersonalRegisterBuilder; the RDLC print keeps using <see cref="rptPersonalRegister"/>.
    /// </summary>
    public class PersonalRegisterStatement
    {
        public List<PersonalRegisterStatementMember> Members { get; set; } = new();
    }

    public class PersonalRegisterStatementMember
    {
        public decimal Mem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public string? TokenNo { get; set; }
        public string? OfficeName { get; set; }
        public string? SuretyMemberNo { get; set; }
        public string? SuretyPerNo { get; set; }
        public string? SuretyName { get; set; }
        /// <summary>The surety's share capital as on the to-date; null when the member has no surety.</summary>
        public double? SuretyShareCapital { get; set; }
        public List<PersonalRegisterAccount> Accounts { get; set; } = new();
        public List<PersonalRegisterMonth> Months { get; set; } = new();
    }

    /// <summary>Deposits: balances the society holds for the member. Loans: balances the member owes.</summary>
    public enum PersonalRegisterSection { Deposits, Loans }

    public class PersonalRegisterAccount
    {
        public PersonalRegisterSection Section { get; set; }
        /// <summary>SC, DEP, RD, FD, DUEBY (suspense creditor), LOAN or DUETO (suspense debtor).</summary>
        public string Module { get; set; } = "";
        public decimal AccountKey { get; set; }
        public string? Name { get; set; }
        /// <summary>Loan, RD or FD number; empty for share capital, thrift-type deposits and suspense ledgers.</summary>
        public string? AccNo { get; set; }
        /// <summary>A loan, RD or FD whose principal, interest and penal all stand at nil at the end of the period.</summary>
        public bool Closed { get; set; }

        public double Opening { get; set; }
        public double Received { get; set; }
        public double Paid { get; set; }
        public double Closing { get; set; }

        // Interest, or dividend on share capital: charged on loans, credited on deposits.
        public double IntOpening { get; set; }
        public double IntAccrued { get; set; }
        public double IntSettled { get; set; }
        public double IntClosing { get; set; }

        public double PenOpening { get; set; }
        public double PenAccrued { get; set; }
        public double PenSettled { get; set; }
        public double PenClosing { get; set; }

        public List<PersonalRegisterLine> Lines { get; set; } = new();

        // The summary's interest columns. Loan interest and penal are both owed by the member, so they add up;
        // deposit penal is owed by the member while deposit interest is owed to them, so it stays out.
        public bool PenalInSummary => Section == PersonalRegisterSection.Loans;
        public double SummaryIntOpening => IntOpening + (PenalInSummary ? PenOpening : 0);
        public double SummaryIntAccrued => IntAccrued + (PenalInSummary ? PenAccrued : 0);
        public double SummaryIntSettled => IntSettled + (PenalInSummary ? PenSettled : 0);
        public double SummaryIntClosing => IntClosing + (PenalInSummary ? PenClosing : 0);
    }

    /// <summary>One date on one account: every row of that date merged.</summary>
    public class PersonalRegisterLine
    {
        public DateTime Date { get; set; }
        public string Particulars { get; set; } = "";
        public string? Voucher { get; set; }
        public double Received { get; set; }
        public double Paid { get; set; }
        /// <summary>Principal balance after the line.</summary>
        public double Balance { get; set; }
        public double IntAccrued { get; set; }
        public double IntSettled { get; set; }
        public double IntBalance { get; set; }
        public double PenAccrued { get; set; }
        public double PenSettled { get; set; }
        public double PenBalance { get; set; }
    }

    /// <summary>Money that moved in one month. Salary means a recovery appropriation voucher (Voc_Type 2).</summary>
    public class PersonalRegisterMonth
    {
        /// <summary>First day of the month.</summary>
        public DateTime Month { get; set; }
        public double SalaryDeposits { get; set; }
        public double SalaryPrincipal { get; set; }
        /// <summary>Loan interest and penal, plus penal on deposits.</summary>
        public double SalaryInterest { get; set; }
        public double SalaryTotal => SalaryDeposits + SalaryPrincipal + SalaryInterest;
        public double OtherReceipts { get; set; }
        public double PaidToMember { get; set; }
    }
}
