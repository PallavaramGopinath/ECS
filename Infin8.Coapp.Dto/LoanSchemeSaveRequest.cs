using Infin8.Coapp.Models;

namespace Infin8.Coapp.Dto;

public class LoanSchemeSaveRequest
{
    public Loan_Schemes LoanScheme { get; set; } = new();
    public List<long> DeductableSchemeIds { get; set; } = new();
}
