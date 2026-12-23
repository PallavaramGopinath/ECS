using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public class EcsShareCapitalSetupRepository : Repository<Ecs_ShareCapital_Setup>, IEcsShareCapitalSetupRepository
{
    public CSISContext CSISContext => (CSISContext)Context;
    public EcsShareCapitalSetupRepository(DbContext context) : base(context) { }

    public Task<bool> IsEcsAsync(string brCode) =>
        (from b in CSISContext.Gen_Bank_Name
         where b.BrCode == brCode && b.Bank_Type == 3
         select b).AnyAsync();

    public Task<string?> GetSocietyNameAsync(string brCode) =>
        (from b in CSISContext.Gen_Bank_Name
         where b.BrCode == brCode
         select b.Bank_Name).FirstOrDefaultAsync();

    public Task<List<EcsShareCapitalSchemeVM>> GetSchemeCatalogAsync(string brCode) =>
        (from s in CSISContext.Loan_Schemes
         where s.BrCode == brCode
         orderby s.Scheme_Id
         select new EcsShareCapitalSchemeVM
         {
             SchemeId = s.Scheme_Id, SchemeName = s.Scheme_Name,
             MatchShareCapital = s.MatchShareCapital,
             IsAvailable = s.Loan_Type == 1 && !s.Scheme_Delete
         }).ToListAsync();

    public Task<Ecs_ShareCapital_Setup?> GetSetupAsync(string brCode) =>
        (from s in CSISContext.Ecs_ShareCapital_Setup
         where s.BrCode == brCode
         select s).SingleOrDefaultAsync();

    public Task<List<Ecs_ShareCapital_Loan_Schemes>> GetSelectionsAsync(string brCode) =>
        (from s in CSISContext.Ecs_ShareCapital_Loan_Schemes
         where s.BrCode == brCode
         orderby s.Scheme_Id
         select s).ToListAsync();

    public Task<List<Map_General>> GetMappingsAsync(string brCode) =>
        (from m in CSISContext.Map_General where m.BrCode == brCode select m).ToListAsync();

    public Task<string?> GetLedgerNameAsync(decimal ledgerId, string brCode) =>
        (from l in CSISContext.Fin_Ledger
         where l.Led_Id == ledgerId && l.BrCode == brCode && !l.Led_Delete
         select l.Led_Name).SingleOrDefaultAsync();

    /// <summary>The begun day (B), else the next day not begun (N): the same day login puts in the token.</summary>
    public Task<DateTime?> GetBusinessDateAsync(string brCode) =>
        (from d in CSISContext.Business_Day
         where d.BrCode == brCode && (d.Calendar_Status == "B" || d.Calendar_Status == "N") && !d.Calendar_Delete
         orderby d.Calendar_Status == "B" ? 0 : 1, d.Calendar_Date
         select (DateTime?)d.Calendar_Date).FirstOrDefaultAsync();

    public async Task LockForSaveAsync()
    {
        // All setup saves use this lock before MAX+1 allocation or reading the revision.
        // Catalogue/mapping writes wait until the short setup transaction finishes.
        await CSISContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'");
        await CSISContext.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtext('ecs_sharecapital_setup'), 0)");
        await CSISContext.Database.ExecuteSqlRawAsync(
            "LOCK TABLE loan_schemes, map_general, gen_bank_name, fin_ledger, business_day IN SHARE MODE");
    }

    public async Task AddSetupAsync(Ecs_ShareCapital_Setup setup)
    {
        setup.SCSetup_Id = (await CSISContext.Ecs_ShareCapital_Setup.MaxAsync(s => (decimal?)s.SCSetup_Id) ?? 0) + 1;
        await CSISContext.Ecs_ShareCapital_Setup.AddAsync(setup);
    }

    public Task<mem_master?> GetOpenMemberAsync(decimal memberId, string brCode) =>
        (from m in CSISContext.mem_master.AsNoTracking()
         where m.mem_id == memberId && m.brcode == brCode && !m.memberdelete && !m.isaccountclosed && !m.ismemexpired
         select m).SingleOrDefaultAsync();

    public Task<List<EcsShareCapitalLoanVM>> GetPrincipalLoansAsync(decimal memberId, IEnumerable<long> schemeIds,
        DateTime asOn, string brCode)
    {
        var ids = schemeIds.Distinct().ToList();
        var end = asOn.Date.AddDays(1);
        return (from l in CSISContext.Loan_Master
                join t in CSISContext.Loan_Trn on l.Loan_Id equals t.Loan_Id
                where l.BrCode == brCode && t.BrCode == brCode && l.Mem_Id == memberId
                      && ids.Contains(l.Scheme_Id) && l.Loan_Type == 1 && l.San_Date < end
                      && !l.Loan_Delete && l.Voc_Status == "V" && !t.TrnTr_Delete && t.Voc_Status == "V"
                      && t.Trn_Date < end
                group new { l, t } by new { l.Loan_Id, l.Loan_No, l.Scheme_Id, l.IsAccountClosed } into g
                orderby g.Key.Loan_Id
                select new EcsShareCapitalLoanVM
                {
                    LoanId = g.Key.Loan_Id, LoanNo = g.Key.Loan_No, SchemeId = g.Key.Scheme_Id,
                    IsClosed = g.Key.IsAccountClosed,
                    PrincipalOutstanding = g.Sum(x => x.t.Disb_Amt) - g.Sum(x => x.t.PrlColl_Amt)
                }).ToListAsync();
    }

    public async Task LockLoanCalculationAsync(bool includeShareCapitalSetup = true)
    {
        // Short table locks deliberately coordinate with ALL existing posting paths,
        // including paths that do not take an advisory lock. Acquire before any reads/ids.
        // This conservative initial policy can be narrowed once all writers share account locks.
        await CSISContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'");
        if (includeShareCapitalSetup)
            await CSISContext.Database.ExecuteSqlRawAsync(
                "LOCK TABLE ecs_sharecapital_setup, ecs_sharecapital_loan_schemes IN SHARE MODE");
        await CSISContext.Database.ExecuteSqlRawAsync(
            "LOCK TABLE loan_schemes, map_general, gen_bank_name, fin_ledger, business_day, mem_master IN SHARE MODE");
        await CSISContext.Database.ExecuteSqlRawAsync(
            "LOCK TABLE loan_sanction, loan_sanction_trn, loan_eligibility, loan_master, loan_trn, mem_trn, loan_disb, loan_inst, loan_roi, deposit_trn, fin_voucher, fin_voucher_trn, fin_voucher_bank IN SHARE ROW EXCLUSIVE MODE");
    }

    public async Task AddSelectionsAsync(List<Ecs_ShareCapital_Loan_Schemes> selections)
    {
        if (selections.Count == 0) return;
        var next = await CSISContext.Ecs_ShareCapital_Loan_Schemes.MaxAsync(s => (decimal?)s.SCSelection_Id) ?? 0;
        foreach (var row in selections) row.SCSelection_Id = ++next;
        await CSISContext.Ecs_ShareCapital_Loan_Schemes.AddRangeAsync(selections);
    }
}
