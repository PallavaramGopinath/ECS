using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

internal class MemCollectionPriorityRepository : Repository<Mem_CollectionPriority>, IMemCollectionPriorityRepository
{
    public CSISContext CSISContext => (CSISContext)Context;
    public MemCollectionPriorityRepository(DbContext context) : base(context) { }

    public Task<List<Mem_CollectionPriority>> GetMemCollectionPriorityAsync(string brCode) =>
        (from p in CSISContext.Mem_CollectionPriority
         where p.BrCode == brCode && p.Is_Active
         orderby p.PriorityNo, p.Priority_Id
         select p).ToListAsync();

    // Held until the handler commits: serialises MAX+1 allocation and order changes per branch.
    public Task LockAsync(string brCode) => CSISContext.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({"collection-priority:" + brCode}, 0))");

    public async Task<List<CollectionPriorityOptionVM>> GetOptionsAsync(string brCode)
    {
        var options = new List<CollectionPriorityOptionVM>();
        var zero = BranchScopedId.Floor(brCode);
        var ledgers = await (from l in CSISContext.Fin_Ledger
                             where l.BrCode == brCode && !l.Led_Delete
                             select new { l.Led_Id, l.Led_Name }).ToDictionaryAsync(l => l.Led_Id, l => l.Led_Name ?? "");
        var loans = await (from s in CSISContext.Loan_Schemes
                           where s.BrCode == brCode && !s.Scheme_Delete && (s.Loan_Type == 1 || s.Loan_Type == 6)
                           orderby s.Scheme_Name
                           select new { s.Scheme_Id, s.Scheme_Name, s.PILed_Id, s.IntLed_Id, s.PrlLed_Id }).ToListAsync();
        foreach (var s in loans)
            Add($"loan:{s.Scheme_Id}", "Loan scheme", s.Scheme_Name,
                Row("LPI", s.PILed_Id, s.Scheme_Id), Row("LI", s.IntLed_Id, s.Scheme_Id),
                Row("LP", s.PrlLed_Id, s.Scheme_Id), Row("LP1", s.PrlLed_Id, s.Scheme_Id));

        var deposits = await (from d in CSISContext.Deposit_Masters
                              where d.BrCode == brCode && d.Is_Active
                              orderby d.Deposit_Name
                              select new { d.Deposit_Id, d.Deposit_Name, d.Led_Id, d.PI_Led_Id }).ToListAsync();
        foreach (var d in deposits)
        {
            var rows = new List<CollectionPriorityRowVM>();
            if (d.PI_Led_Id > zero) rows.Add(Row("DPI", d.PI_Led_Id.Value, deposit: d.Deposit_Id));
            rows.Add(Row("D", d.Led_Id, deposit: d.Deposit_Id));
            Add($"deposit:{d.Deposit_Id}", "Deposit", d.Deposit_Name, rows.ToArray());
        }

        var rdLedger = await (from m in CSISContext.Map_General
                              where m.BrCode == brCode
                              select (decimal?)m.RD_Led_Id).FirstOrDefaultAsync();
        if (rdLedger.HasValue && ledgers.ContainsKey(rdLedger.Value))
            Add("rd", "Recurring deposit", "Recurring Deposit", Row("RD", rdLedger.Value));
        else
        {
            // ECS uses the RD product ledger; migrated branches may have no legacy general mapping.
            var rdLedgers = await (from s in CSISContext.TermDeposit_Schemes
                                   where s.BrCode == brCode && s.TDSchemeType == "R" && !s.TDScheme_Delete
                                   select s.Led_Id).Distinct().ToListAsync();
            foreach (var ledger in rdLedgers)
                Add(rdLedgers.Count == 1 ? "rd" : $"rd:{ledger}", "Recurring deposit",
                    rdLedgers.Count == 1 ? "Recurring Deposit" : ledgers.GetValueOrDefault(ledger), Row("RD", ledger));
        }
        Add("dto:all", "Due to", "All Due To Ledgers", Row("DTO", zero));
        var suspense = await (from m in CSISContext.Map_SuspenseAccounts
                              join l in CSISContext.Fin_Ledger on m.Led_Id equals l.Led_Id
                              where m.BrCode == brCode && l.BrCode == brCode && !l.Led_Delete && (m.Sus_Type == 1 || m.Sus_Type == 2)
                              orderby l.Led_Name
                              select new { m.Sus_Type, l.Led_Id, l.Led_Name }).ToListAsync();
        foreach (var l in suspense)
            Add($"suspense:{l.Sus_Type}:{l.Led_Id}", l.Sus_Type == 1 ? "Due to" : "Due by / excess recovery",
                l.Led_Name, Row(l.Sus_Type == 1 ? "DTO" : "DBY", l.Led_Id));
        Add("advance", "Advance loan collection", "Advance Loan Collection", Row("LPA", zero));
        return options;

        CollectionPriorityRowVM Row(string type, decimal ledger, long scheme = 0, int deposit = 0) =>
            new() { Type = type, LedgerId = ledger, SchemeId = scheme, DepositId = deposit,
                LedgerName = ledgers.GetValueOrDefault(ledger, ledger == zero ? "All / not applicable" : "Ledger unavailable") };

        void Add(string key, string category, string? name, params CollectionPriorityRowVM[] rows)
        {
            // An unmapped ledger must not become a selectable priority.
            if (rows.Any(r => r.LedgerId != zero && !ledgers.ContainsKey(r.LedgerId))) return;
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 50) return;
            foreach (var row in rows) row.Name = name;
            options.Add(new() { Key = key, Category = category, Name = name, Rows = rows.ToList() });
        }
    }

    public async Task InsertAsync(List<Mem_CollectionPriority> existing, List<CollectionPriorityRowVM> rows,
        int position, string brCode, decimal userId)
    {
        foreach (var p in existing.Where(p => p.PriorityNo >= position))
            p.PriorityNo = checked(p.PriorityNo + rows.Count);
        var max = await (from p in CSISContext.Mem_CollectionPriority
                         where p.BrCode == brCode
                         select (decimal?)p.Priority_Id).MaxAsync();
        foreach (var row in rows)
        {
            max = BranchScopedId.Next(brCode, max);
            CSISContext.Mem_CollectionPriority.Add(new Mem_CollectionPriority
            {
                Priority_Id = max.Value, PriorityNo = position++, PriorityName = row.Name,
                PriorityType = row.Type, Scheme_Id = row.SchemeId, Deposit_Id = row.DepositId,
                PriorityLed_Id = row.LedgerId, Is_Active = true, BrCode = brCode, Usr_Id = userId
            });
        }
    }
}
