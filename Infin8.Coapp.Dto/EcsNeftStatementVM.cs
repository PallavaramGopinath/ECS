namespace Infin8.Coapp.Dto;

public enum EcsNeftBank { Tnsc, Sbi }

public sealed record EcsNeftStatementVM(EcsNeftBank Bank, string Remitter, string AccountNo, string? Email,
    string Reference, DateTime ValueDate, List<EcsNeftPaymentVM> Payments);

// Scheme is the bank narration in saved statements, including older vouchers with a scheme name.
public sealed record EcsNeftPaymentVM(string? MemberNo, string Name, string AccountNo, string Ifsc,
    string BankName, bool IsSbi, string Scheme, decimal Amount);

public sealed record EcsNeftBeneficiaryVM(decimal MemberId, string? MemberNo, string? Name, string? AccountNo,
    string? Ifsc, string? BankCode, string? BankName);
