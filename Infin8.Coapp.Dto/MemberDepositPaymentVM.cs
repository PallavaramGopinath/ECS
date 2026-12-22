namespace Infin8.Coapp.Dto;

// Staged settlements store the number. Add new kinds at the end only.
public enum MemberSettlementKind
{
    ShareCapital, Creditor, Debtor, Dividend, Deposit, DepositInterest, DepositPenal,
    Savings, SavingsInterest, WelfareAllocation, LoanPrincipal, LoanInterest, LoanPenal,
    TermPrincipal, TermInterest, TermInterestRecovery, TermPenal,
    WelfareShareReceived, WelfareSharePaid
}

public sealed record MemberSettlementLine(MemberSettlementKind Kind, decimal AccountId,
    decimal LedgerId, string Particulars, bool Recoverable, decimal Balance, decimal Fresh = 0,
    decimal PeriodId = 0, DateTime? InterestThrough = null, decimal SubledgerId = 0)
{
    public decimal Amount => Balance + Fresh;
}

public sealed record MemberSettlementBank(decimal Id, string Name);

public sealed class MemberDepositPaymentVM
{
    public const int AccountId = 27;
    public const string AdjustmentMode = "adjustment";

    public const string SettlementLedgerStatus = "DPS";

    public decimal MemberId { get; init; }
    public string Member { get; init; } = "";
    public DateTime Date { get; init; }
    public decimal YearId { get; init; }
    public List<MemberSettlementLine> Lines { get; init; } = [];
    public List<decimal> TermDepositIds { get; init; } = [];
    public List<string> Blockers { get; init; } = [];
    public List<MemberSettlementBank> Banks { get; set; } = [];
    public bool AwaitingDayBegin { get; set; }
    public bool CashAvailable { get; set; }
    public string Revision { get; set; } = "";
    public decimal Payable => Lines.Where(line => !line.Recoverable).Sum(line => line.Amount);
    public decimal Recoverable => Lines.Where(line => line.Recoverable).Sum(line => line.Amount);
    public decimal Net => Payable - Recoverable;

    public IEnumerable<MemberSettlementLine> LoanRecoveries() => Lines.Where(line =>
        line.Kind is MemberSettlementKind.LoanPrincipal or MemberSettlementKind.LoanInterest or MemberSettlementKind.LoanPenal);
}

public sealed record MemberDepositPaymentRequest(string Revision, string? Mode, decimal BankId,
    string? Reference, DateTime? ReferenceDate);

public sealed record MemberDepositPaymentStaging(MemberDepositPaymentVM Settlement, MemberDepositPaymentRequest Payment,
    decimal? VoucherId = null);

public sealed record MemberDepositPaymentHistoryItem(decimal StagingId, string Member, decimal? VoucherId);
