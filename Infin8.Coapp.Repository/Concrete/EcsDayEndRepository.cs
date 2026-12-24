using Infin8.Coapp.Models;
using Infin8.Coapp.Utility.Enums;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record CloseStaging(List<Staging_Master> Masters, List<Staging_Details> Details,
    HashSet<decimal> Vouchers, List<string> Issues);

public sealed partial class EcsFinalDemandRepository
{
    public Task<EcsDayEndSummary?> CompletedAsync(string branch, DateOnly day) =>
        db.EcsDayEndSummary.AsNoTracking().SingleOrDefaultAsync(s=>s.BrCode==branch && s.BusinessDate==day);

    public Task<List<Business_Day>> CalendarAsync(string branch, DateTime day)
    {
        var next=new DateTime(day.Year,day.Month,1).AddMonths(1);
        return db.Business_Day.AsNoTracking().Where(c=>c.BrCode==branch && !c.Calendar_Delete &&
            (c.Calendar_Status=="B" || c.Calendar_Date>=day && c.Calendar_Date<next))
            .OrderBy(c=>c.Calendar_Date).ToListAsync();
    }

    public async Task<CloseStaging> StagingAsync(string branch,DateTime day)
    {
        var end=day.Date.AddDays(1);
        var masters=await db.Staging_Master.AsNoTracking().Where(m=>m.BrCode==branch && m.Created_Date<end).ToListAsync();
        var ids=masters.Select(m=>m.Staging_Id).ToArray();
        var details=await db.Staging_Details.AsNoTracking().Where(d=>d.BrCode==branch &&
            (d.Created_Date<end || ids.Contains(d.Staging_Id))).ToListAsync();
        var refs=masters.Select(m=>m.Voc_Id??0).Concat(details.Select(d=>d.Voc_Id??0)).Distinct().ToArray();
        var vouchers=await db.Fin_Voucher.Where(v=>v.BrCode==branch && !v.Voc_Delete && refs.Contains(v.Voc_Id))
            .Select(v=>v.Voc_Id).ToHashSetAsync();
        // Active ledger and sanction records can await verification independently of staging.
        List<string> issues=[];
        foreach(var review in await db.Ecs41Review.Where(x=>x.BrCode==branch).Take(20).ToListAsync())
            issues.Add($"Reconcile {review.Issue} ({review.Reference}).");
        async Task Check(string module,IQueryable<decimal> pending)
        {
            foreach(var id in await pending.Take(20).ToListAsync())
                issues.Add($"{module} {id} requires verification or reconciliation.");
        }
        await Check("Voucher",db.Fin_Voucher.Where(v=>v.BrCode==branch && !v.Voc_Delete &&
            v.Voc_Date<end && v.Voc_Status!="V").Select(v=>v.Voc_Id));
        await Check("Voucher line",db.Fin_Voucher_Trn.Where(t=>t.BrCode==branch && !t.FinVocTr_Delete &&
            t.Voc_Status!="V" && !db.Fin_Voucher.Any(v=>v.BrCode==branch && v.Voc_Id==t.Voc_Id && v.Voc_Date>=end))
            .Select(t=>t.Voc_Trn_Id));
        await Check("Loan sanction",db.Loan_Sanction.Where(t=>t.BrCode==branch && !t.LoanSanction_Delete &&
            (t.SanctionDate==null || t.SanctionDate<end) && t.Voc_Status!="V").Select(t=>t.LoanSanction_Id));
        await Check("Sanction line",db.Loan_Sanction_Trn.Where(t=>t.BrCode==branch && !t.LoanSanctionTr_Delete &&
            t.Voc_Status!="V" && !db.Loan_Sanction.Any(a=>a.BrCode==branch && a.LoanSanction_Id==t.LoanSanction_Id &&
                a.SanctionDate>=end)).Select(t=>t.LoanSanctionTr_Id));
        await Check("Loan",db.Loan_Master.Where(t=>t.BrCode==branch && !t.Loan_Delete && t.San_Date<end &&
            t.Voc_Status!="V").Select(t=>t.Loan_Id));
        await Check("Disbursement",db.Loan_Disb.Where(t=>t.BrCode==branch && !t.LoanDisb_Delete &&
            t.Disb_Date<end && t.Voc_Status!="V").Select(t=>t.Disb_Id));
        await Check("Loan rate",db.Loan_Roi.Where(t=>t.BrCode==branch && !t.Loanroi_Delete &&
            t.Roi_Wef<end && t.Voc_Status!="V").Select(t=>t.Roi_Id));
        await Check("Loan entry",db.Loan_Trn.Where(t=>t.BrCode==branch && !t.TrnTr_Delete &&
            t.Trn_Date<end && t.Voc_Status!="V").Select(t=>t.Trn_Id));
        await Check("Term deposit",db.TermDeposit_Master.Where(t=>t.BrCode==branch && !t.TD_Delete &&
            t.AccountOpenDate<end && t.Voc_Status!="V").Select(t=>t.TD_Id));
        await Check("Deposit entry",db.TermDeposit_Trn.Where(t=>t.BrCode==branch && !t.TD_Delete &&
            t.Trn_Date<end && t.Voc_Status!="V").Select(t=>t.TDTrn_Id));
        await Check("Member entry",db.Mem_Trn.Where(t=>t.BrCode==branch && !t.MemTrn_Delete &&
            t.Trn_Date<end && t.Voc_Status!="V").Select(t=>t.Mem_Trn_Id));
        await Check("Demand",db.Mem_Demand_Master.Where(t=>t.BrCode==branch && !t.DemandMaster_Delete &&
            t.DemandCalculationDate<end && t.Voc_Status!="V").Select(t=>t.Demand_Id));
        if (await db.Staging_Balance.AnyAsync(b=>b.BrCode==branch && !b.Balance_Delete && b.Accounting_Date==day))
            issues.Add($"Closing balances already exist for {day:d}. Reconcile before closing.");
        return new(masters,details,vouchers,issues);
    }

    public async Task FinishAsync(string branch, DateTime day, decimal year, CloseStaging staging)
    {
        var ids=staging.Masters.Select(m=>m.Staging_Id).ToArray();
        var history=await db.Staging_History.AsNoTracking().Where(h=>h.BrCode==branch && ids.Contains(h.Staging_Id))
            .GroupBy(h=>h.Staging_Id).Select(g=>new {Id=g.Key,Count=g.Count()}).ToDictionaryAsync(x=>x.Id,x=>x.Count);
        if (staging.Details.Where(d=>d.Staging_Status=="V").GroupBy(d=>d.Staging_Id)
            .Any(g=>history.GetValueOrDefault(g.Key)!=g.Count()))
            throw new InvalidOperationException("Verified staging history count did not reconcile.");
        var posted=await db.Staging_Balance.AsNoTracking().Where(b=>b.BrCode==branch && !b.Balance_Delete &&
            b.Accounting_Date==day && b.Yr_Id==year).ToDictionaryAsync(b=>b.Ledger_Id);
        var balances=await db.Fin_Ledger_Trn.AsNoTracking().Where(t=>t.BrCode==branch && !t.LedgerTrn_Delete &&
            t.Yr_Id==year).Select(t=>new {t.Led_Id,t.OB_Amt,t.Tot_Rpt_Amt,t.Tot_Pmt_Amt,t.CB_Amt}).ToListAsync();
        if (posted.Count==0 || balances.Count!=posted.Count)
            throw new InvalidOperationException("Closing ledger count does not match the branch balances.");
        foreach(var t in balances)
            if (!posted.TryGetValue(t.Led_Id,out var b) || b.Opening_Balance!=t.OB_Amt ||
                b.Receipt!=t.Tot_Rpt_Amt || b.Payment!=t.Tot_Pmt_Amt || b.Closing_Balance!=t.CB_Amt)
                throw new InvalidOperationException($"Closing balance mismatch on ledger {t.Led_Id}.");
        var details=await db.Staging_Details.Where(d=>d.BrCode==branch && ids.Contains(d.Staging_Id)).ExecuteDeleteAsync();
        var masters=await db.Staging_Master.Where(m=>m.BrCode==branch && ids.Contains(m.Staging_Id)).ExecuteDeleteAsync();
        if (details!=staging.Details.Count || masters!=ids.Length)
            throw new InvalidOperationException("Staging or closing balance reconciliation failed.");
        var count=await db.Business_Day.Where(c=>c.BrCode==branch && c.Calendar_Date==day && c.Yr_Id==year &&
            !c.Calendar_Delete && c.Calendar_Status=="B").ExecuteUpdateAsync(s=>s.SetProperty(c=>c.Calendar_Status,"E"));
        if (count!=1) throw new InvalidOperationException("The open business day changed.");
    }

    public async Task LockWriterAsync(string branch,DateTime date,decimal? year=null)
    {
        if (db.Database.CurrentTransaction==null) throw new InvalidOperationException("A branch transaction is required.");
        var payments=new MemberDepositPaymentRepository(db);
        await payments.LockAsync(branch);
        if (!await IsGatedAsync(branch)) return;
        var open=await OpenDayAsync(branch);
        if (open.Calendar_Date!=date.Date || year.HasValue && open.Yr_Id!=year)
            throw new BusinessDayException($"This transaction is dated {date:dd-MM-yyyy} but the open business day is {open.Calendar_Date:dd-MM-yyyy}. Sign in again and re-enter it.");
    }

    // Spec 46: every ECS branch posts only to its begun day, with or without the daily-interest cutover.
    private async Task<bool> IsGatedAsync(string branch) =>
        await db.Gen_Bank_Name.AnyAsync(b=>b.BrCode==branch && b.Bank_Type==(int)InstitutionType.ECS) ||
        await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled);

    private async Task<Business_Day> OpenDayAsync(string branch) =>
        await new MemberDepositPaymentRepository(db).GetBusinessDayAsync(branch)
            ?? throw new BusinessDayException("The business day is not open. Day Begin must be done first.");

    // withdraw: a delete or a rejection, which must stay possible for a line left over from an earlier day.
    public async Task LockStagingAsync(decimal id,string status,string? branch=null,decimal? year=null,bool withdraw=false)
    {
        // Older entry points supply only an ID. Resolve the lock key, then reread all facts.
        branch??=await db.Staging_Master.AsNoTracking().Where(m=>m.Staging_Id==id).Select(m=>m.BrCode).SingleAsync();
        if (string.IsNullOrEmpty(branch)) throw new InvalidOperationException("Missing staging branch.");
        await new MemberDepositPaymentRepository(db).LockAsync(branch);
        var m=await db.Staging_Master.AsNoTracking().SingleOrDefaultAsync(x=>x.BrCode==branch && x.Staging_Id==id);
        if (!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled))
        {
            if (withdraw && await IsGatedAsync(branch)) await OpenDayAsync(branch);
            else if (m!=null) await LockWriterAsync(branch,m.Created_Date,year);
            return;
        }
        if (m==null || m.Staging_Status!=status)
            throw new InvalidOperationException($"Staging {id} is no longer at this stage.");
        await LockWriterAsync(branch,m.Created_Date,year);
        if (await db.Staging_Details.AnyAsync(d=>d.Staging_Id==id && (d.BrCode!=branch ||
            d.Staging_Status!=status || d.Created_Date.Date!=m.Created_Date.Date)))
            throw new InvalidOperationException($"Inconsistent details for staging {id}.");
    }

    public Task<decimal> DraftAsync(string branch,decimal user,decimal member,string status,DateTime date) =>
        db.Staging_Master.AsNoTracking().Where(m=>m.BrCode==branch && m.Created_By==user && m.Member_Id==member &&
            m.Staging_Status==status && m.Created_Date==date).Select(m=>m.Staging_Id).FirstOrDefaultAsync();

    public async Task<T> StageWriteAsync<T>(string branch, DateTime date, Func<Task<T>> write)
    {
        await using var tx=db.Database.CurrentTransaction==null ? await db.Database.BeginTransactionAsync() : null;
        await LockWriterAsync(branch,date);
        var result=await write();
        if (tx!=null && result is not false) await tx.CommitAsync();
        return result;
    }

    public async Task CheckYearAsync(string branch,DateTime date,decimal year)
    {
        if (await db.Fin_Yr_Master.CountAsync(y=>y.BrCode==branch && y.Yr_Id==year && !y.Yr_closed &&
            y.From_Date<=date && date<=y.To_Date)!=1)
            throw new InvalidOperationException($"Check the open financial year for {date:dd-MM-yyyy}.");
    }

    // The March deposit schedule is reconciled separately by FinaliseAsync. Compare each
    // loan head, including closed loans, to the independent verified transaction ledger.
    public async Task<List<LoanYearBalance>> LoanYearAsync(string branch,DateTime day)
    {
        var end=DateOnly.FromDateTime(day);
        var start=new DateOnly(day.Year-1,4,1);
        var streams=await db.EcsInterestCoverage.AsNoTracking().Where(c=>c.BrCode==branch &&
            c.Product=="LOAN" && c.Opening_Date<=end).ToListAsync();
        var ids=streams.Select(c=>c.Stream_Id).ToArray();
        var events=await db.EcsInterestEvent.Where(e=>e.BrCode==branch && ids.Contains(e.Stream_Id) &&
            e.BusinessDate<=end && e.Kind!="checkpoint").GroupBy(e=>e.Stream_Id)
            .Select(g=>new {Stream=g.Key,
                Opening=g.Sum(e=>e.BusinessDate<start || e.Kind=="opening" ? e.Amount : 0m),
                Earned=g.Sum(e=>e.BusinessDate>=start && e.Kind=="earning" ? e.Amount : 0m),
                Adjusted=g.Sum(e=>e.BusinessDate>=start && e.Kind=="correction" ? e.Amount : 0m)})
            .ToDictionaryAsync(x=>x.Stream);
        // Restore the original settlement in the year of its reversal, preserving last March's opening.
        var allocations=await db.EcsInterestAllocation.AsNoTracking().Where(a=>a.BrCode==branch &&
            ids.Contains(a.Stream_Id) && a.Effective_Date<=end && (a.Kind=="settlement" || a.Kind=="reversal"))
            .Select(a=>new {a.Stream_Id,a.Allocation_Id,a.Kind,a.Reverses,a.Effective_Date,a.Amount}).ToListAsync();
        var reversals=allocations.Where(a=>a.Reverses.HasValue).ToDictionary(a=>a.Reverses!.Value,a=>a.Effective_Date);
        var paid=allocations.Where(a=>a.Kind=="settlement").GroupBy(a=>a.Stream_Id).ToDictionary(g=>g.Key,g=>
        {
            var prior=g.Where(a=>a.Effective_Date<start && (!reversals.TryGetValue(a.Allocation_Id,out var date) || date>=start)).Sum(a=>a.Amount);
            return new { Prior=prior, Current=g.Where(a=>!reversals.ContainsKey(a.Allocation_Id)).Sum(a=>a.Amount)-prior };
        });
        var balances=await db.Loan_Trn.Where(t=>t.BrCode==branch && !t.TrnTr_Delete && t.Voc_Status=="V" && t.Trn_Date<=day)
            .GroupBy(t=>t.Loan_Id).Select(g=>new {Loan=g.Key,
                Ordinary=g.Sum(t=>(decimal)t.IntCalc_Amt-(decimal)t.IntColl_Amt),
                Penal=g.Sum(t=>(decimal)t.PICalc_Amt-(decimal)t.PIColl_Amt)}).ToDictionaryAsync(x=>x.Loan);
        var results=new List<LoanYearBalance>();
        foreach(var c in streams)
        {
            var e=events.GetValueOrDefault(c.Stream_Id);
            var a=paid.GetValueOrDefault(c.Stream_Id);
            var t=balances.GetValueOrDefault(c.Account_Id);
            var row=new LoanYearBalance(c.Head,(e?.Opening??0)-(a?.Prior??0),e?.Earned??0,
                e?.Adjusted??0,a?.Current??0,(c.Head=="ordinary" ? t?.Ordinary : t?.Penal)??0);
            if (!row.Balanced) throw new InvalidOperationException($"Annual {c.Head} mismatch on loan {c.Account_Id}.");
            results.Add(row);
        }
        return results.GroupBy(x=>x.Head).Select(g=>new LoanYearBalance(g.Key,g.Sum(x=>x.Opening),
            g.Sum(x=>x.Earned),g.Sum(x=>x.Adjusted),g.Sum(x=>x.Paid),g.Sum(x=>x.Closing))).ToList();
    }
}

public sealed record LoanYearBalance(string Head,decimal Opening,decimal Earned,decimal Adjusted,decimal Paid,decimal Closing)
{
    public bool Balanced=>Closing>=0 && Opening+Earned+Adjusted-Paid==Closing;
}
