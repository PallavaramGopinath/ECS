using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

[Table("ecs41_sundry_link")]
public sealed class Ecs41SundryLink
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public DateOnly Due_Date { get; set; }
    public decimal Mem_Id { get; set; }
    public decimal Led_Id { get; set; }
    public decimal Demand_Id { get; set; }
    public decimal Detail_Id { get; set; }
    public decimal Mem_Trn_Id { get; set; }
    public decimal Preliminary_Id { get; set; }
    public decimal Preliminary_Detail_Id { get; set; }
    public decimal Amount { get; set; }
}

[Table("ecs41_projection")]
public sealed class Ecs41Projection
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public decimal Demand_Id { get; set; }
    public decimal Detail_Id { get; set; }
    public long Stream_Id { get; set; }
    public DateOnly Period_Start { get; set; }
    public DateOnly Due_Date { get; set; }
    public decimal Estimate { get; set; }
    [Column(TypeName = "jsonb")]
    public string Assumptions { get; set; } = "";
}

[Table("ecs41_projection_result")]
public sealed class Ecs41ProjectionResult
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public decimal Detail_Id { get; set; }
    public long Stream_Id { get; set; }
    public long Revision { get; set; }
    public decimal Actual { get; set; }
    public DateOnly As_Of { get; set; }
    public decimal Usr_Id { get; set; }
    [Column(TypeName = "jsonb")]
    public string Evidence { get; set; } = "";
}

[Table("ecs41_office_snapshot")]
public sealed class Ecs41OfficeSnapshot
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public decimal Demand_Id { get; set; }
    public decimal Office_Id { get; set; }
    public long Version { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime Generated_At { get; set; }
    public decimal Usr_Id { get; set; }
    public string Template_Version { get; set; } = "";
    public string Output_Format { get; set; } = "";
    [Column(TypeName = "jsonb")]
    public string Display_Data { get; set; } = "";
    public decimal Total { get; set; }
    public decimal Excluded { get; set; }
    public byte[] Rendered_Copy { get; set; } = [];
}

[Table("ecs41_dispatch")]
public sealed class Ecs41Dispatch
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public decimal Demand_Id { get; set; }
    public decimal Office_Id { get; set; }
    public long Version { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime Dispatched_At { get; set; }
    public decimal Usr_Id { get; set; }
    public string Evidence { get; set; } = "";
}
