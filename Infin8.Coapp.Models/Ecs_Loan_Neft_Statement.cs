using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Models;

public sealed class Ecs_Loan_Neft_Statement
{
    [Key]
    public decimal Voc_Id { get; set; }
    public string BrCode { get; set; } = "";
    public string Statement { get; set; } = "";
}
