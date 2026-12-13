namespace Infin8.Coapp.Dto
{
    /// <summary>
    /// Everything the society dashboard (/society-dashboard) shows, as on the caller's business day.
    /// Built by SocietyDashboardHandler from live ECS tables; amounts in rupees.
    /// </summary>
    public class SocietyDashboardVM
    {
        public string SocietyName { get; set; } = "";
        public DateTime BusinessDay { get; set; }
        public DateTime YearStart { get; set; }
        public string? Error { get; set; }

        // Membership
        public int ActiveMembers { get; set; }
        public int InactiveMembers { get; set; }
        public int ExpiredMembers { get; set; }
        public List<DashboardMemberType> MemberTypes { get; set; } = new();
        public double ShareCapital { get; set; }
        public List<DashboardMemberLedger> MemberLedgers { get; set; } = new();

        // Loans
        public int LiveLoans { get; set; }
        public double LoanOutstanding { get; set; }
        public List<DashboardLoanScheme> LoanSchemes { get; set; } = new();
        public List<DashboardMonthFlow> LoanFlow { get; set; } = new();
        public List<DashboardCollection> CollectionThisMonth { get; set; } = new();
        public List<DashboardCollection> CollectionThisYear { get; set; } = new();

        // Salary demand and recovery, one entry per posted demand of the year
        public List<DashboardDemandMonth> DemandRecovery { get; set; } = new();

        // Deposits
        public double DepositBalance { get; set; }
        public List<DashboardDeposit> Deposits { get; set; } = new();

        // Accounts
        public double CashAndBank { get; set; }
        public List<DashboardLedgerBalance> CashAndBankLedgers { get; set; } = new();
        public double Income { get; set; }
        public double Expenditure { get; set; }
        public double Surplus => Income - Expenditure;
    }

    public class DashboardMemberType
    {
        public int MemberType { get; set; }
        public string Name { get; set; } = "";
        public int Members { get; set; }
        public double ShareCapital { get; set; }
    }

    /// <summary>A member sundry ledger: Due By (debtor, mem_trn type 1) or Due To (creditor, type 2).</summary>
    public class DashboardMemberLedger
    {
        public string Kind { get; set; } = "";
        public decimal LedgerId { get; set; }
        public string LedgerName { get; set; } = "";
        public int Members { get; set; }
        public double Receipts { get; set; }
        public double Payments { get; set; }
        public double Balance { get; set; }
    }

    public class DashboardLoanScheme
    {
        public long SchemeId { get; set; }
        public string SchemeName { get; set; } = "";
        public int LiveLoans { get; set; }
        public double Disbursed { get; set; }
        public double Outstanding { get; set; }
    }

    public class DashboardMonthFlow
    {
        public DateTime Month { get; set; }
        public double Disbursed { get; set; }
        public double PrincipalCollected { get; set; }
        public double InterestCollected { get; set; }
    }

    public class DashboardCollection
    {
        public long SchemeId { get; set; }
        public string SchemeName { get; set; } = "";
        public double Principal { get; set; }
        public double Interest { get; set; }
        public double Iod { get; set; }
        public double Penal { get; set; }
        public double Total => Principal + Interest + Iod + Penal;
    }

    /// <summary>
    /// One posted demand (mem_demand_master): current demand, arrears carried in it, and what the pay offices'
    /// recoveries appropriated against it (Σ total_collection, advance and excess lines included). Stopped lines are left out.
    /// </summary>
    public class DashboardDemandMonth
    {
        public decimal DemandId { get; set; }
        public DateTime DemandDate { get; set; }
        public int Members { get; set; }
        public double CurrentDemand { get; set; }
        public double ArrearDemand { get; set; }
        public double TotalDemand { get; set; }
        public double Recovered { get; set; }
        public int Offices { get; set; }
        public int OfficesAppropriated { get; set; }
        public int OfficesSaved { get; set; }

        /// <summary>Recovered (every office saved), In progress (some appropriated or saved), or Pending.</summary>
        public string Status => Offices > 0 && OfficesSaved == Offices ? "Recovered"
            : OfficesAppropriated > 0 || OfficesSaved > 0 ? "In progress"
            : "Pending";

        /// <summary>Recovered as a percentage of the current demand; null until something is recovered.</summary>
        public double? RecoveryPercent => Recovered > 0 && CurrentDemand > 0 ? Recovered / CurrentDemand * 100 : null;
    }

    public class DashboardDeposit
    {
        public string Kind { get; set; } = "";
        public string Name { get; set; } = "";
        public int Accounts { get; set; }
        public double Balance { get; set; }
    }

    public class DashboardLedgerBalance
    {
        public decimal LedgerId { get; set; }
        public string LedgerName { get; set; } = "";
        public bool IsCash { get; set; }
        public double Balance { get; set; }
    }

    /// <summary>Flat rows the repository returns; the handler shapes them into the VM.</summary>
    public class DashboardMemberRow
    {
        public int MemberType { get; set; }
        public int MemberStatus { get; set; }
        public bool IsExpired { get; set; }
        public int Members { get; set; }
    }

    public class DashboardAmountRow
    {
        public int Key { get; set; }
        public double Amount { get; set; }
    }

    public class DashboardLoanRow
    {
        public long SchemeId { get; set; }
        public double Disbursed { get; set; }
        public double Outstanding { get; set; }
    }

    public class DashboardFlowRow
    {
        public long SchemeId { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
        public double Disbursed { get; set; }
        public double Principal { get; set; }
        public double Interest { get; set; }
        public double Iod { get; set; }
        public double Penal { get; set; }
    }

    public class DashboardMemberLedgerRow
    {
        public int TrnType { get; set; }
        public decimal LedgerId { get; set; }
        public string LedgerName { get; set; } = "";
        public decimal MemberId { get; set; }
        public double Receipts { get; set; }
        public double Payments { get; set; }
    }

    public class DashboardDemandRow
    {
        public decimal DemandId { get; set; }
        public DateTime DemandDate { get; set; }
        public int Members { get; set; }
        public double CurrentDemand { get; set; }
        public double TotalDemand { get; set; }
        public double Recovered { get; set; }
    }

    public class DashboardDemandOfficeRow
    {
        public decimal DemandId { get; set; }
        public int Offices { get; set; }
        public int Appropriated { get; set; }
        public int Saved { get; set; }
    }

    public class DashboardNameRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class DashboardDepositRow
    {
        public long Id { get; set; }
        public decimal AccountId { get; set; }
        public double Balance { get; set; }
    }
}
