using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Models;

public class Ecs_ShareCapital_Loan_Schemes
{
    [Key]
    public decimal SCSelection_Id { get; set; }
    public string? BrCode { get; set; }
    public long Scheme_Id { get; set; }
    public bool IsSelected { get; set; }
    public bool SCSelection_Delete { get; set; }
    public decimal Usr_Id { get; set; }
    public decimal Yr_Id { get; set; }
    public DateTime Selection_Date { get; set; }
}
