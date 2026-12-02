namespace Infin8.Coapp.Dto;

public class PostedVoucherPrintVM : DtoVoucher
{
    public double Amount { get; set; }
    public List<EcsRecoveryDebitVM> BankReferences { get; set; } = new();
}
