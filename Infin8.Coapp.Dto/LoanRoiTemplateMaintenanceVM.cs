using Infin8.Coapp.Models;

namespace Infin8.Coapp.Dto;

public class LoanRoiTemplateChangeRequest
{
    public Loan_Roi_Template Original { get; set; } = new();
    public Loan_Roi_Template Updated { get; set; } = new();
}

public class LoanRoiTemplateMaintenanceResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public List<Loan_Roi_Template> Templates { get; set; } = new();
}
