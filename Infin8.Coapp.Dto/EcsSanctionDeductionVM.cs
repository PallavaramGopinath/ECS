namespace Infin8.Coapp.Dto;

/// <summary>One sanction deduction (spec 43 §4). Id 0 = a new one.</summary>
public class EcsSanctionDeductionVM
{
    public const string FromMember = "M";
    public const string FromSurety = "S";

    public decimal Id { get; set; }
    public decimal LedgerId { get; set; }
    public string? LedgerName { get; set; }
    public string DeductFrom { get; set; } = FromMember;
    public bool IsActive { get; set; } = true;

    public string DeductFromText => DeductFrom == FromSurety ? "Surety member" : "Member";
}

public class EcsSanctionDeductionSetupVM
{
    public List<EcsSanctionDeductionVM> Deductions { get; set; } = new();
    public List<DropdownItem> Ledgers { get; set; } = new();
}

public class EcsSanctionDeductionSaveResultVM
{
    public bool Success { get; set; }
    public string? Message { get; set; }
}
