namespace Infin8.Coapp.Dto;

public record DepositInterestLine(decimal Id, string? Number, decimal Member, string? Holder, string Type,
    string? Scheme, DateTime ValueDate, DateTime Maturity, double Rate, decimal PrincipalLedger,
    decimal InterestLedger, string Rule, DateTime? Applied, decimal Calculated, decimal Paid, decimal Earned,
    string? Warning)
{
    public decimal Recorded => Calculated - Paid;
    public decimal Unpaid => Math.Max(0, Earned - Paid);
    public decimal Accrued => Math.Max(0, Earned - Calculated);
}
public record LaterDepositPayment(decimal Deposit, DateTime Date, decimal Voucher, double Paid);
public record DepositSchedule(DateTime BusinessDate, DateTime Through, decimal Year, bool Saved,
    List<DepositInterestLine> Lines);
public record DepositMovement(DateTime Day, decimal Deposit, string? Number, decimal Run, decimal Voucher,
    DateTime? Applied, double Calculated, double Paid, string? Reconciliation = null);
