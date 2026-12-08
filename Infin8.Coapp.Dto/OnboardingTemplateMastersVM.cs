namespace Infin8.Coapp.Dto
{
    /// <summary>
    /// Spec 37 §6: the masters of the template society (appsettings Onboarding:TemplateBrCode) that pre-fill a new
    /// society's Setup workbook. Ids are the template society's own; the pre-fill turns them into workbook codes.
    /// </summary>
    public class OnboardingTemplateMastersVM
    {
        public string BrCode { get; set; } = string.Empty;
        public List<OnbMasterGroup> Groups { get; set; } = new();
        public List<OnbMasterLedger> Ledgers { get; set; } = new();
        public OnbMasterGeneral? General { get; set; }
        public List<OnbMasterBank> Banks { get; set; } = new();
        public List<OnbMasterSuspense> Suspense { get; set; } = new();
        public List<OnbMasterOffice> Offices { get; set; } = new();
        public List<OnbMasterDeposit> Deposits { get; set; } = new();
        public List<OnbMasterLoanScheme> LoanSchemes { get; set; } = new();
        public List<OnbMasterLoanRate> LoanRates { get; set; } = new();
        public List<OnbMasterTdScheme> TdSchemes { get; set; } = new();
        public List<OnbMasterTdRate> TdRates { get; set; } = new();
        public List<OnbMasterDepositRule> DepositRules { get; set; } = new();
        public List<OnbMasterPriority> Priorities { get; set; } = new();
        public List<OnbMasterComponent> Components { get; set; } = new();
        public OnbMasterPayTemplate? PayTemplate { get; set; }
        public List<OnbMasterPayInfo> PayInfo { get; set; } = new();
    }

    public record OnbMasterGroup(decimal Id, string? Name, int FnlId, int SlNo);
    public record OnbMasterLedger(decimal Id, string? No, string? Name, decimal GroupId);
    public record OnbMasterGeneral(decimal CashLedId, decimal ShareCapitalLedId, decimal DividendLedId, decimal ThriftDepositId,
        decimal FamilyWelfareDepositId, bool IsMemNo, int RetirementAgeInMonths, double MaxLoanLimit, int MinInstalmentsForLoan,
        double ShareCapitalPercentageOnLoanOs, int DemandRestrictedAmount, bool IsFdIntCalcOnMonthBasis);
    public record OnbMasterBank(decimal LedId, string? AccountNo);
    public record OnbMasterSuspense(decimal LedId, int SusType, int IntCalcApplication, decimal IntLedId);
    public record OnbMasterOffice(decimal Id, string? Name, bool FactoryRecovery, string? Notes);
    public record OnbMasterDeposit(decimal Id, string? Name, decimal LedId, decimal InterestLedId, decimal? PiLedId, double Percentage,
        double MaximumAmount, double FixedAmount, string? Frequency, int DemandMonth, double PercentageTowardsOtherLedger,
        decimal OtherLedId, bool IsOptionAllowed, bool IsArrearDemandApplicable, int InterestCalculationPeriod,
        double? InterestRate, double? PenalRate, DateOnly? Wef);
    public record OnbMasterLoanScheme(long Id, string? Name, int LoanType, int InstType, decimal PrlLedId, decimal IntLedId,
        decimal PiLedId, double MaximumLoanAmount, int MaximumPrincipalPeriod, string? LoanNoStartWith, int SuretyRequired);
    public record OnbMasterLoanRate(long SchemeId, DateTime Wef, double Roi, double Pi);
    public record OnbMasterTdScheme(long Id, string? Name, string? Type, int MinimumPeriod, int MaximumPeriod, string? PeriodType,
        decimal LedId, decimal IntLedId, decimal PiLedId);
    public record OnbMasterTdRate(long SchemeId, DateTime Wef, int PeriodBegin, int PeriodEnd, string? PeriodType, double Roi, double PenalRateForRd);
    /// <summary>Kind "FC" (termdeposit_fctemplate) or "LE" (termdeposit_loaneligibletemplate).</summary>
    public record OnbMasterDepositRule(string Kind, int TdType, DateTime? Wef, double Percent);
    public record OnbMasterPriority(int No, string? Type, long? SchemeId, int? DepositId, decimal? LedId);
    public record OnbMasterComponent(string? Code, string? Name, int Type, decimal LedId, string? Method, string? Basis,
        double MaximumAmount, bool IsDaApplicable, int DisplayOrder);
    public record OnbMasterPayTemplate(DateTime? Wef, double DaPercent, double PfPercent, double PfRoi, decimal SalaryLedId,
        decimal EmpPfLedId, decimal BanksPfLedId, decimal IntOnPfLedId, decimal ExGratiaLedId, decimal BonusLedId);
    public record OnbMasterPayInfo(int Type, string? Name);
}
