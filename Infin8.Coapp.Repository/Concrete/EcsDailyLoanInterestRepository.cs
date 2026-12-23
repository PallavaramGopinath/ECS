using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record DailyLoanAccount(Loan_Master Loan, Loan_Schemes? Scheme, bool? Expired, DateTime? ExpiredOn)
{
    public bool OrdinaryAccruingReviewed { get; init; }
    public bool OrdinaryExempt { get; init; }
    public bool PenalExempt { get; init; }
    public ProductRule? CollectionRule { get; init; }
    public bool NoInterest => CollectionRule==null && OrdinaryExempt && (PenalExempt || Scheme?.PI_Application is 0 or 1);
}

public sealed record DailyLoanBook(List<DailyLoanAccount> Accounts, ILookup<decimal, Loan_Trn> Rows,
    ILookup<decimal, Loan_Roi> Rates, ILookup<decimal, EcsInterestCoverage> Coverage,
    ILookup<long, EcsInterestEvent> Events, ILookup<long, EcsInterestAllocation> Allocations);

public sealed record LoanInterestHistory(List<EcsInterestCoverage> Coverage,
    ILookup<long, EcsInterestEvent> Events, ILookup<long, EcsInterestAllocation> Allocations);

/// <summary>41a loan inputs. Ledger and event inserts share CalendarHandler's transaction.</summary>
public sealed class EcsDailyLoanInterestRepository(CSISContext context) : EcsInterestPostingRepository(context)
{
    public Task<Ecs41Cutover?> CutoverAsync(string branch) =>
        db.Ecs41Cutover.AsNoTracking().SingleOrDefaultAsync(x => x.BrCode == branch && x.Enabled);

    public async Task<DailyLoanBook> ReadAsync(string branch, DateOnly through, DateOnly? rateThrough = null, decimal[]? onlyLoans = null, bool historical = false, EcsProductRules? rehearsal = null)
    {
        var day = through.ToDateTime(TimeOnly.MinValue);
        var rateEnd = (rateThrough ?? through).ToDateTime(TimeOnly.MinValue);
        // Do not use the salary demand's Loan_Type or member eligibility filters here.
        var accounts = await (from l in db.Loan_Master
            join s in db.Loan_Schemes.Where(x => x.BrCode == branch && !x.Scheme_Delete && x.Voc_Status == "V")
                on l.Scheme_Id equals s.Scheme_Id into schemes
            from s in schemes.DefaultIfEmpty()
            join m in db.mem_master.Where(x => x.brcode == branch) on l.Mem_Id equals m.mem_id into members
            from m in members.DefaultIfEmpty()
            where l.BrCode == branch && (onlyLoans == null || onlyLoans.Contains(l.Loan_Id)) &&
                (!l.IsAccountClosed || historical && l.AccountClosedDate>day) && !l.Loan_Delete && l.Voc_Status == "V"
            orderby l.Loan_Id
            select new DailyLoanAccount(l, s, m == null ? null : m.ismemexpired, m.expireddate))
            .AsNoTracking().ToListAsync();
        var ids = accounts.Select(x => x.Loan.Loan_Id).ToArray();
        var rows = await (from t in db.Loan_Trn
            where t.BrCode == branch && ids.Contains(t.Loan_Id) && t.Trn_Date <= day
                && !t.TrnTr_Delete && t.Voc_Status == "V"
            orderby t.Loan_Id, t.Trn_Date, t.Trn_SlNo
            select new Loan_Trn
            {
                Trn_Id = t.Trn_Id, Loan_Id = t.Loan_Id, Trn_Status = t.Trn_Status, Trn_Date = t.Trn_Date,
                Due_Date = t.Due_Date, Disb_Date = t.Disb_Date, Disb_Amt = t.Disb_Amt,
                Prl_Dem = t.Prl_Dem, PrlColl_Amt = t.PrlColl_Amt,
                IntCalc_Date = t.IntCalc_Date, IntCalc_Amt = t.IntCalc_Amt, IntColl_Amt = t.IntColl_Amt,
                PICalc_Date = t.PICalc_Date, PICalc_Amt = t.PICalc_Amt, PIColl_Amt = t.PIColl_Amt
            }).ToListAsync();
        var rules=rehearsal ?? await new EcsDepositInterestRepository(db).ActiveRulesAsync(branch,through);
        bool allRates=rules.HasRules;
        var rates = await (from r in db.Loan_Roi
            where r.BrCode == branch && ids.Contains(r.Loan_Id) && r.Agency == "S"
                && !r.Loanroi_Delete && r.Voc_Status == "V" && (allRates || r.Roi_Wef <= rateEnd)
            orderby r.Loan_Id, r.Roi_Wef, r.Roi_Id
            select r).AsNoTracking().ToListAsync();
        var history = await HistoryAsync(branch, ids, through);
        var transactions=rows.ToLookup(t=>t.Loan_Id);
        if(rules.HasRules)
        {
            var schedule=rates.ToLookup(r=>r.Loan_Id);
            var coverage=history.Coverage.ToLookup(c=>c.Account_Id);
            var ledgers=await new EcsDepositInterestRepository(db).LedgersAsync(branch);
            for(int i=0;i<accounts.Count;i++)
            {
                var a=accounts[i];
                var l=a.Loan;
                var id=l.Loan_Id;
                bool Exempt(string head,bool rate,bool activity) => EcsProductRules.Exempt(
                    rules.Resolve(branch,"LOAN",l.Scheme_Id,l.Mem_Id,id,head,through,rateThrough??through),
                    rate,activity,coverage[id].Any(x=>x.Head==head));
                bool ordinary=Exempt("ordinary",l.Roi!=0 || schedule[id].Any(t=>t.Roi!=0),
                    transactions[id].Any(t=>t.IntCalc_Amt!=0 || t.IntColl_Amt!=0));
                var piRule=rules.Resolve(branch,"LOAN",l.Scheme_Id,l.Mem_Id,id,"penal",through,rateThrough??through);
                var collection=piRule?.Treatment=="collection-only" ? piRule : null;
                if(collection!=null && (a.Scheme?.PI_Application is not (0 or 1) ||
                    !ledgers.Contains(a.Scheme.PILed_Id) || schedule[id].Any(t=>DateOnly.FromDateTime(t.Roi_Wef)>=collection.From && t.Pi!=0)))
                    throw new InvalidOperationException($"Loan {id} collection-only rule conflicts with penalty terms or mapping.");
                bool penal=collection==null && Exempt("penal",l.Pi!=0 || schedule[id].Any(t=>t.Pi!=0),
                    transactions[id].Any(t=>t.PICalc_Amt!=0 || t.PIColl_Amt!=0));
                if((ordinary || penal || collection!=null) && (a.Scheme==null || !ledgers.Contains(a.Scheme.PrlLed_Id)))
                    throw new InvalidOperationException($"Loan {id} requires a verified principal ledger.");
                accounts[i]=a with { CollectionRule=collection,OrdinaryExempt=ordinary,PenalExempt=penal,
                    OrdinaryAccruingReviewed=rules.Resolve(branch,"LOAN",l.Scheme_Id,l.Mem_Id,id,"ordinary",through,
                        rateThrough??through)?.Treatment=="accruing" };
            }
        }
        return new(accounts, transactions, rates.Where(r=>r.Roi_Wef<=rateEnd).ToLookup(r => r.Loan_Id),
            history.Coverage.ToLookup(c => c.Account_Id), history.Events, history.Allocations);
    }

    public async Task<LoanInterestHistory> HistoryAsync(string branch, decimal[] ids, DateOnly through)
    {
        var coverage = await db.EcsInterestCoverage.AsNoTracking()
            .Where(c => c.BrCode == branch && c.Product == "LOAN" && ids.Contains(c.Account_Id)).ToListAsync();
        var streams = coverage.Select(c => c.Stream_Id).ToArray();
        var events = await db.EcsInterestEvent.AsNoTracking()
            .Where(e => e.BrCode == branch && streams.Contains(e.Stream_Id)
                && e.BusinessDate <= through && e.Kind != "checkpoint").ToListAsync();
        var allocations = await db.EcsInterestAllocation.AsNoTracking()
            .Where(a => a.BrCode == branch && streams.Contains(a.Stream_Id)
                && a.Effective_Date <= through && (a.Kind == "settlement" || a.Kind == "reversal")).ToListAsync();
        return new(coverage, events.ToLookup(e => e.Stream_Id), allocations.ToLookup(a => a.Stream_Id));
    }

    public async Task<(decimal? LastId, Dictionary<decimal, int> Serials)> SerialsAsync(string branch)
    {
        var all = db.Loan_Trn.Where(t => t.BrCode == branch);
        // The branch may own rows numbered outside its range, so take the last id from the range itself.
        var floor = Infin8.Coapp.Utility.BranchScopedId.Floor(branch);
        var limit = floor + Infin8.Coapp.Utility.BranchScopedId.MaxRunningNumber;
        return (await db.Loan_Trn.Where(t => t.Trn_Id >= floor && t.Trn_Id <= limit).MaxAsync(t => (decimal?)t.Trn_Id),
            await all.GroupBy(t => t.Loan_Id).Select(g => new { Id = g.Key, Last = g.Max(t => t.Trn_SlNo) })
                .ToDictionaryAsync(t => t.Id, t => t.Last));
    }
}
