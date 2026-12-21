using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

[Table("ecs41_cutover")]
public sealed class Ecs41Cutover
{
    [Key]
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public DateOnly Cutover_Date { get; set; }
    public bool Enabled { get; set; }
    public long? Expected_Heads { get; set; }
    public decimal? Reviewed_By { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime? Reviewed_At { get; set; }
    [Column(TypeName = "jsonb")]
    public string? Evidence { get; set; }
}

[Table("ecs41_install")]
public sealed class Ecs41Install
{
    [Key]
    public string Revision { get; set; } = "";
    [Column(TypeName = "timestamp without time zone")]
    public DateTime Installed_At { get; set; }
    public string Original_Type { get; set; } = "";
    public long Member_Rows { get; set; }
    [Column(TypeName = "jsonb")]
    public string Catalog_Snapshot { get; set; } = "";
}

[Table("ecs41_legacy_residue")]
public sealed class Ecs41LegacyResidue
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public decimal Demand_Id { get; set; }
    public decimal Detail_Id { get; set; }
    public string Field_Name { get; set; } = "";
    public decimal Original_Value { get; set; }
}
