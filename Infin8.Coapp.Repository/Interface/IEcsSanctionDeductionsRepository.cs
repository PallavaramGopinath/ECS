using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository;

public interface IEcsSanctionDeductionsRepository
{
    /// <summary>The branch's deductions; activeOnly also leaves out deleted ledgers.</summary>
    Task<List<EcsSanctionDeductionVM>> GetDeductionsAsync(string brCode, bool activeOnly);
    /// <summary>Live ledgers of the branch, without cash, bank and loan scheme ledgers.</summary>
    Task<List<DropdownItem>> GetSelectableLedgersAsync(string brCode);
    Task<Loan_Sanction_Deductions?> GetByIdAsync(decimal id, string brCode);
    Task<Loan_Sanction_Deductions?> GetByLedgerAsync(decimal ledgerId, string deductFrom, string brCode);
    Task LockForSaveAsync();
    Task AddDeductionAsync(Loan_Sanction_Deductions row);
}
