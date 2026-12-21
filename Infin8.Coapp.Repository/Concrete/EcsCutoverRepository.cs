using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record CutoverInventory(Ecs41Cutover? Registration,List<Business_Day> Calendar,
    List<EcsInterestCoverage> Streams,List<EcsInterestEvent> Events,List<Ecs41Review> Issues,
    int PrecisionRows,List<AnnualDepositSchedule> Schedules,List<MemberLedgerActivity> OtherLedgers,
    int Completed,int Allocations,int ZeroVouchers);

public sealed record MemberLedgerActivity(decimal Ledger,int Type,decimal Calculated,decimal Paid);
public sealed record OpeningControl(string Product,decimal Account,decimal Member,decimal Ordinary,decimal Penal);

public sealed partial class EcsFinalDemandRepository
{
    // Start from transactions rather than the master list, so missing or closed masters cannot hide residuals.
    public async Task<List<OpeningControl>> OpeningControlsAsync(string branch,DateTime before)
    {
        var terms=await db.TermDeposit_Trn.Where(t=>t.BrCode==branch && !t.TD_Delete && t.Voc_Status=="V" &&
            t.Trn_Date<before).GroupBy(t=>t.TD_Id).Select(g=>new OpeningControl("TERM",g.Key,0,
                g.Sum(t=>(decimal)t.InterestCalculatedAmount-(decimal)t.InterestPaidAmount),
                g.Sum(t=>(decimal)t.PenalCalculatedAmount-(decimal)t.PenalReceivedAmount))).ToListAsync();
        var members=await db.Deposit_Trn.Where(t=>t.BrCode==branch && t.Is_Active && t.Trn_Date<before)
            .GroupBy(t=>new { t.Deposit_Id,t.Mem_Id }).Select(g=>new OpeningControl("D",g.Key.Deposit_Id,g.Key.Mem_Id,
                g.Sum(t=>(decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount),
                g.Sum(t=>(decimal)t.Penal_Interest_Calculated_Amount-(decimal)t.Penal_Interest_Received_Amount))).ToListAsync();
        return [..terms,..members];
    }

    // Deliberately no enable, enrol, lock, or staging operation. Use a single consistent snapshot.
    public async Task<CutoverInventory> InventoryAsync(string branch)
    {
        if(db.Database.CurrentTransaction==null || db.ChangeTracker.HasChanges() ||
            !await db.Database.SqlQueryRaw<bool>("""
                SELECT current_setting('transaction_read_only')='on'
                   AND current_setting('transaction_isolation') IN ('repeatable read','serializable') AS "Value"
                """).SingleAsync())
            throw new InvalidOperationException("Cutover checks require a clean read-only repeatable-read transaction.");
        var registration=await db.Ecs41Cutover.AsNoTracking().SingleOrDefaultAsync(x=>x.BrCode==branch);
        if(registration?.Enabled==true) throw new InvalidOperationException("Cutover rehearsal requires a disabled branch.");
        var calendar=await db.Business_Day.AsNoTracking().Where(x=>x.BrCode==branch && !x.Calendar_Delete)
            .OrderBy(x=>x.Calendar_Date).ToListAsync();
        var streams=await db.EcsInterestCoverage.AsNoTracking().Where(x=>x.BrCode==branch).ToListAsync();
        var events=await db.EcsInterestEvent.AsNoTracking().Where(x=>x.BrCode==branch).ToListAsync();
        var issues=await db.Ecs41Review.AsNoTracking().Where(x=>x.BrCode==branch).ToListAsync();
        var precision=await db.Ecs41LegacyResidue.CountAsync(x=>x.BrCode==branch);
        var schedules=await db.Set<AnnualDepositSchedule>().AsNoTracking().Where(x=>x.BrCode==branch).ToListAsync();
        var other=await db.Mem_Trn.Where(t=>t.BrCode==branch && !t.MemTrn_Delete && t.Voc_Status=="V"
            && (t.IntCalc_Amt!=0 || t.IntPaid_Amt!=0)).GroupBy(t=>new {t.Led_Id,t.Trn_Type})
            .Select(g=>new MemberLedgerActivity(g.Key.Led_Id,g.Key.Trn_Type,g.Sum(t=>(decimal)t.IntCalc_Amt),
                g.Sum(t=>(decimal)t.IntPaid_Amt))).ToListAsync();
        var zero=Infin8.Coapp.Utility.BranchScopedId.Floor(branch);
        return new(registration,calendar,streams,events,issues,precision,schedules,other,
            await db.EcsDayEndSummary.CountAsync(x=>x.BrCode==branch),
            await db.EcsInterestAllocation.CountAsync(x=>x.BrCode==branch),
            await db.Fin_Voucher.CountAsync(x=>x.BrCode==branch && !x.Voc_Delete && x.Voc_Id==zero));
    }
}
