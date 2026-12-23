using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Models;

/// <summary>A ledger that may be deducted by hand on ECS Loan Sanction, from the borrower or the surety (spec 43).</summary>
public class Loan_Sanction_Deductions
{
    [Key]
    public decimal Id { get; set; }
    public decimal Ledger_Id { get; set; }
    /// <summary>"M" = member (borrower), "S" = surety member.</summary>
    public string? Deduct_From { get; set; }
    public bool Is_Active { get; set; } = true;
    public string? BrCode { get; set; }
    public decimal Usr_Id { get; set; }
    public decimal Yr_Id { get; set; }
}
