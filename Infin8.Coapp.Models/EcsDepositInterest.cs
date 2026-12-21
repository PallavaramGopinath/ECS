using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

[Table("ecs_td_schedule")]
public class AnnualDepositSchedule
{
    public string BrCode { get; set; } = "";
    public decimal Yr_Id { get; set; }
    public decimal Usr_Id { get; set; }
    public DateTime BusinessDate { get; set; }
    public string Payload { get; set; } = "";
    public int? Ecs41_Schema_Version { get; set; }
}

[Table("ecs_td_rule")]
public class DepositContractRule
{
    public string BrCode { get; set; } = "";
    public decimal TD_Id { get; set; }
    public string Method { get; set; } = "";
    public DateTime? NextUncounted { get; set; }
    public decimal? ReconciledThroughId { get; set; }
}
