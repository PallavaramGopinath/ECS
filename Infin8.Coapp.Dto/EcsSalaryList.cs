namespace Infin8.Coapp.Dto;

public sealed class SalaryListVM
{
    public decimal DemandId { get; set; }
    public decimal OfficeId { get; set; }
    public long Version { get; set; }
    public string OfficeName { get; set; } = "";
    public DateOnly CalculationDate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateTime GeneratedAt { get; set; }
    public decimal GeneratedBy { get; set; }
    public decimal Total { get; set; }
    public decimal Excluded { get; set; }
    public int Members { get; set; }
    public bool Historical { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public decimal? DispatchedBy { get; set; }
    public string? Evidence { get; set; }
}

public sealed record SalaryDispatchVM(decimal DemandId,decimal OfficeId,long Version,string Evidence);

