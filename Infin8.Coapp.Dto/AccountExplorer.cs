namespace Infin8.Coapp.Dto;

public class AccountMovement
{
    public decimal Receipts { get; set; }
    public decimal Payments { get; set; }
}

public class AccountLedgerBalance : AccountMovement
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = "";
    public decimal LedgerId { get; set; }
    public string LedgerName { get; set; } = "";
    public decimal Opening { get; set; }
    public bool ReceiptsIncreaseBalance { get; set; }
    public decimal Closing => BalanceAfter(Opening, Receipts, Payments);

    public decimal BalanceAfter(decimal opening, decimal receipts, decimal payments) =>
        opening + (ReceiptsIncreaseBalance ? receipts - payments : payments - receipts);
}

public class StatementLedgerBalance : AccountLedgerBalance
{
    public int FinalId { get; set; }
    public string? FinalName { get; set; }
    public int GroupOrder { get; set; }
    public string? LedgerCode { get; set; }
    public int LedgerOrder { get; set; }
}

public class AccountDayMovement : AccountMovement
{
    public DateTime Date { get; set; }
}

public class AccountVoucherMovement : AccountMovement
{
    public decimal VoucherId { get; set; }
    public string? Number { get; set; }
    public string? ReceiptNumber { get; set; }
    public string? PaymentNumber { get; set; }
    public string? Narration { get; set; }
}
