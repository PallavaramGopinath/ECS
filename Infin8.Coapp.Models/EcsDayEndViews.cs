using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

public sealed class Ecs41Ledger
{
    [MaxLength(11)]
    public string? BrCode { get; set; }
    public string? Ledger_Type { get; set; }
    public decimal? Ledger_Id { get; set; }
    public decimal? Account_Id { get; set; }
    public decimal? Member_Id { get; set; }
    public DateOnly? Posted { get; set; }
    public decimal? Yr_Id { get; set; }
    public decimal? Voc_Id { get; set; }
    public decimal? Ordinary { get; set; }
    public decimal? Penal { get; set; }
    public bool? Cash_Free { get; set; }
}

public sealed class Ecs41PrecisionReview
{
    [MaxLength(11)]
    public string? BrCode { get; set; }
    public decimal? Demand_Id { get; set; }
    public decimal? Detail_Id { get; set; }
    [MaxLength(1)]
    public string? Demand_Type { get; set; }
    public DateOnly? DemandDate { get; set; }
    public bool? Settled_Legacy { get; set; }
    public string? Field_Name { get; set; }
    public decimal? Original_Value { get; set; }
    public string? Issue { get; set; }
    public decimal? Rounded_Rupees { get; set; }
    public decimal? Difference_Rupees { get; set; }
    public string? Severity { get; set; }
}

public sealed class Ecs41Review
{
    [MaxLength(11)]
    public string? BrCode { get; set; }
    public string? Issue { get; set; }
    public string? Reference { get; set; }
}

public sealed class Ecs41Catalog
{
    [Column(TypeName = "jsonb")]
    public string? Snapshot { get; set; }
}
