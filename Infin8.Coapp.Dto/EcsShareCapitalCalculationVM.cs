namespace Infin8.Coapp.Dto;

public class EcsShareCapitalLoanVM
{
    public decimal LoanId { get; set; }
    public string? LoanNo { get; set; }
    public long SchemeId { get; set; }
    public string? SchemeName { get; set; }
    public double PrincipalOutstanding { get; set; }
    public bool IsClosed { get; set; }
    public double PrincipalRecovery { get; set; }
    public double RemainingPrincipal { get; set; }
}

public class EcsPrincipalRecoveryVM
{
    public decimal LoanId { get; set; }
    public double Amount { get; set; }
}

public class EcsShareCapitalRecoveryChoiceVM
{
    public string Status { get; set; } = "";
    public double Amount { get; set; }
}

/// <summary>Versioned, server-calculated sanction snapshot; monetary values retain paise.</summary>
public class EcsShareCapitalCalculationVM
{
    public int RuleVersion { get; set; } = 3;
    public string BrCode { get; set; } = "";
    public DateTime BusinessDate { get; set; }
    public long SetupRevision { get; set; }
    public List<long> SelectedSchemeIds { get; set; } = new();
    public long CurrentSchemeId { get; set; }
    public bool CurrentSchemeSelected { get; set; }
    public int MatchShareCapital { get; set; }
    public decimal ShareCapitalLedgerId { get; set; }
    public string? ShareCapitalLedgerName { get; set; }
    public double Percentage { get; set; }
    public decimal MemberId { get; set; }
    public decimal SuretyId { get; set; }
    public double CurrentLoanAmount { get; set; }
    public List<EcsShareCapitalLoanVM> Loans { get; set; } = new();
    public double SelectedPrincipalOutstanding { get; set; }
    public double QualifyingBase { get; set; }
    public double RawRequirement { get; set; }
    public double RequiredCapital { get; set; }
    public double MemberHeldCapital { get; set; }
    public double SuretyHeldCapital { get; set; }
    public double MemberShortfall { get; set; }
    public double SuretyShortfall { get; set; }
    public string? NoMatchingReason { get; set; }
    public string InputFingerprint { get; set; } = "";
    public double SelectedPrincipalBeforeRecovery { get; set; }
    public double PrincipalRecoveredFromProceeds { get; set; }
    // Explicit operator choices, retained with the sanction's authenticated user/date audit.
    public List<EcsShareCapitalRecoveryChoiceVM> RecoveryChoices { get; set; } = new();
    public double MemberRecoveryAmount { get; set; }
    public double SuretyRecoveryAmount { get; set; }
}
