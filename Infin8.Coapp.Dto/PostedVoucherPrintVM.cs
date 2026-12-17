namespace Infin8.Coapp.Dto;

public enum VoucherSide { Receipt, Payment }

public class PostedVoucherPrintVM : DtoVoucher
{
    public string? Voc_No { get; set; }
    public double Amount { get; set; }
    public string? Member { get; set; }
    public List<PostedVoucherBankReference> BankReferences { get; set; } = new();
    public bool HasReceipt => !string.IsNullOrWhiteSpace(Voc_Rpt_No);
    public bool HasPayment => !string.IsNullOrWhiteSpace(Voc_Pmt_No);

    public IEnumerable<DtoVoucherTrn> MemberSettlementPayments =>
        Transactions.Where(line => line.Status == MemberDepositPaymentVM.SettlementLedgerStatus);

    // A single issued number can include deductions, e.g. penal interest retained from an RD refund.
    public decimal LineAmount(DtoVoucherTrn line, bool receipt)
    {
        if (line.Status == MemberDepositPaymentVM.SettlementLedgerStatus) return 0;
        decimal credit = (decimal)line.Voc_Rpt, debit = (decimal)line.Voc_Pmt;
        return receipt ? credit - (HasPayment ? 0 : debit) : debit - (HasReceipt ? 0 : credit);
    }

    public decimal Total(bool receipt) => Transactions.Sum(line => LineAmount(line, receipt));
}

public class PostedVoucherBankReference : EcsRecoveryDebitVM
{
    public bool IsReceipt { get; set; }
    public string? BankMode { get; set; }
}
