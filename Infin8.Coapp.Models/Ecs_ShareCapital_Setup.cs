using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Models;

/// <summary>Branch setup marker, including an explicitly saved empty selection.</summary>
public class Ecs_ShareCapital_Setup
{
    [Key]
    public decimal SCSetup_Id { get; set; }
    public string? BrCode { get; set; }
    public long Revision { get; set; }
    public bool SCSetup_Delete { get; set; }
    public decimal Usr_Id { get; set; }
    public decimal Yr_Id { get; set; }
    public DateTime Selection_Date { get; set; }
}
