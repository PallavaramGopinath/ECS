using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public class EcsSanctionDeductionsRepository : Repository<Loan_Sanction_Deductions>, IEcsSanctionDeductionsRepository
{
    public CSISContext CSISContext => (CSISContext)Context;
    public EcsSanctionDeductionsRepository(DbContext context) : base(context) { }

    public Task<List<EcsSanctionDeductionVM>> GetDeductionsAsync(string brCode, bool activeOnly) =>
        (from d in CSISContext.Loan_Sanction_Deductions
         join l in CSISContext.Fin_Ledger.Where(x => x.BrCode == brCode) on d.Ledger_Id equals l.Led_Id into ledgers
         from l in ledgers.DefaultIfEmpty()
         where d.BrCode == brCode && (!activeOnly || (d.Is_Active && l != null && !l.Led_Delete))
         orderby l.Led_Name, d.Deduct_From
         select new EcsSanctionDeductionVM
         {
             Id = d.Id, LedgerId = d.Ledger_Id, LedgerName = l.Led_Name,
             DeductFrom = d.Deduct_From!, IsActive = d.Is_Active
         }).ToListAsync();

    public Task<List<DropdownItem>> GetSelectableLedgersAsync(string brCode) =>
        (from l in CSISContext.Fin_Ledger
         where l.BrCode == brCode && !l.Led_Delete
               && !CSISContext.Map_General.Any(m => m.BrCode == brCode && m.Cash_Led_Id == l.Led_Id)
               && !CSISContext.Map_Banks.Any(b => b.BrCode == brCode && b.Led_Id == l.Led_Id)
               && !CSISContext.Loan_Schemes.Any(s => s.BrCode == brCode
                    && (s.PrlLed_Id == l.Led_Id || s.IntLed_Id == l.Led_Id || s.PILed_Id == l.Led_Id))
         orderby l.Led_Name
         select new DropdownItem { Value = l.Led_Id.ToString(), Text = l.Led_Name }).ToListAsync();

    public Task<Loan_Sanction_Deductions?> GetByIdAsync(decimal id, string brCode) =>
        (from d in CSISContext.Loan_Sanction_Deductions where d.Id == id && d.BrCode == brCode select d).FirstOrDefaultAsync();

    public Task<Loan_Sanction_Deductions?> GetByLedgerAsync(decimal ledgerId, string deductFrom, string brCode) =>
        (from d in CSISContext.Loan_Sanction_Deductions
         where d.Ledger_Id == ledgerId && d.Deduct_From == deductFrom && d.BrCode == brCode
         select d).FirstOrDefaultAsync();

    public async Task LockForSaveAsync()
    {
        await CSISContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'");
        await CSISContext.Database.ExecuteSqlRawAsync("LOCK TABLE loan_sanction_deductions IN SHARE ROW EXCLUSIVE MODE");
    }

    public async Task AddDeductionAsync(Loan_Sanction_Deductions row)
    {
        row.Id = BranchScopedId.Next(row.BrCode!, await CSISContext.Loan_Sanction_Deductions.LastIdInRangeAsync(row.BrCode!, d => d.Id));
        await CSISContext.Loan_Sanction_Deductions.AddAsync(row);
    }
}
