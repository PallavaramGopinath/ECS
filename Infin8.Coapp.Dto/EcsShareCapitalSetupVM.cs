namespace Infin8.Coapp.Dto;

public class EcsShareCapitalSchemeVM
{
    public long SchemeId { get; set; }
    public string? SchemeName { get; set; }
    public int MatchShareCapital { get; set; }
    public bool IsAvailable { get; set; }
    public bool IsSelected { get; set; }
}

public class EcsShareCapitalSetupVM
{
    public string BrCode { get; set; } = "";
    public string? SocietyName { get; set; }
    public double Percentage { get; set; }
    public decimal ShareCapitalLedgerId { get; set; }
    public string? ShareCapitalLedgerName { get; set; }
    public bool IsConfigured { get; set; }
    public bool CanSave { get; set; }
    public DateTime? BusinessDate { get; set; }
    public DateTime? LastSavedDate { get; set; }
    public long Revision { get; set; }
    public string ViewToken { get; set; } = "";
    public List<string> ValidationMessages { get; set; } = new();
    public List<EcsShareCapitalSchemeVM> Schemes { get; set; } = new();
    public List<EcsShareCapitalSchemeVM> RemovedSelections { get; set; } = new();
}

public class EcsShareCapitalSetupSaveVM
{
    public string ViewToken { get; set; } = "";
    public List<long> SelectedSchemeIds { get; set; } = new();
}

public class EcsShareCapitalSetupSaveResultVM
{
    public bool Success { get; set; }
    public bool IsConflict { get; set; }
    public string Message { get; set; } = "";
    public EcsShareCapitalSetupVM? Setup { get; set; }
}
