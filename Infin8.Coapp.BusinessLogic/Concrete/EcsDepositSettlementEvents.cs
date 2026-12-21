using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

// Both Checker paths assign ledger ids only after all account entries have been
// prepared. Keep row references until then. Never duplicate the paid or principal leg.
internal sealed class EcsDepositSettlementEvents(IUnitOfWork work)
{
    private readonly List<(EcsInterestEvent Event, TermDeposit_Trn Row)> links = [];

    public async Task PrepareAsync(string branch, decimal stage, List<TermDeposit_Trn> rows)
    {
        var calculated = rows.Where(t => t.InterestCalculatedAmount != 0).ToList();
        if (calculated.Count == 0) return;
        var day = DateOnly.FromDateTime(calculated[0].Trn_Date);
        var repo = work.DepositInterest;
        if (await repo.CutoverAsync(branch,day) == null) return;
        var maker = await repo.MakerAsync(branch,stage);
        var streams = (await repo.StreamsAsync(branch)).Where(c => c.Product != "D").ToDictionary(c => c.Account_Id);
        foreach (var row in calculated)
        {
            if (!streams.TryGetValue(row.TD_Id,out var c))
                throw new EcsRecoveryException($"Missing deposit coverage for settlement of {row.TD_Id}.");
            EcsDepositInterestHandler.ValidateStream(c,day);
            if (row.BrCode != branch || DateOnly.FromDateTime(row.Trn_Date) != day ||
                row.InterestAppliedDate is not DateTime applied || applied.Date > row.Trn_Date.Date)
                throw new EcsRecoveryException("Check deposit settlement branch and application date.");
            var end = DateOnly.FromDateTime(applied);
            var delta = (decimal)row.InterestCalculatedAmount;
            var target = c.Posted_Target + delta;
            EcsInterestEvent Link(decimal amount, EcsInterestEvent? original)
            {
                bool adjustment = original != null;
                if (adjustment && (maker == row.Usr_Id || maker <= 0 || row.Usr_Id <= 0))
                    throw new EcsRecoveryException("Deposit corrections require a separate Checker.");
                return new()
                {
                    BrCode=branch, Stream_Id=c.Stream_Id, Head=c.Head, BusinessDate=day, Yr_Id=row.Yr_Id,
                    Usr_Id=adjustment ? maker : row.Usr_Id, Approved_By=adjustment ? row.Usr_Id : null,
                    Kind=adjustment ? "correction" : "earning", Source="settlement",
                    Source_Ref=$"{stage}/{row.TD_Id}/{original?.Event_Id ?? 0}", Rule_Version=c.Rule_Version,
                    Period_Start=original?.Period_Start ?? c.First_Uncovered, Period_End=original?.Period_End ?? end,
                    Anchor_Date=original?.Anchor_Date ?? c.Anchor_Date, Due_Date=end,
                    Corrects=original?.Event_Id, Reason=adjustment ? "Verified contractual settlement" : null,
                    Amount=amount, Exact_Target=target, Posted_Target=target, Inputs=c.Inputs, Ledger_Type="termdeposit_trn"
                };
            }
            if (delta > 0 && end > c.First_Uncovered)
            {
                links.Add((Link(delta,null),row));
                continue;
            }
            // One SQL correction may consume at most one original earning. Split
            // the calculation only, preserving the single authorised payment.
            var history = await repo.EventsAsync(branch,[c.Stream_Id],day);
            var prior = history.Where(e => e.Kind=="correction").ToLookup(e => e.Corrects);
            var remaining = delta;
            foreach (var original in history.Where(e => e.Kind is "earning" or "opening")
                         .OrderByDescending(e => e.Period_End).ThenByDescending(e => e.Event_Id))
            {
                var available = original.Amount + prior[original.Event_Id].Sum(e => e.Amount);
                if (available <= 0) continue;
                var amount = Math.Max(-available,remaining);
                var part = row;
                if (remaining != delta)
                {
                    part = new() { BrCode=branch, TD_Id=row.TD_Id, Trn_Date=row.Trn_Date, InterestAppliedDate=applied,
                        Voc_Id=row.Voc_Id, Usr_Id=row.Usr_Id, Yr_Id=row.Yr_Id };
                    rows.Add(part);
                }
                part.InterestCalculatedAmount=(double)amount;
                links.Add((Link(amount,original),part));
                remaining -= amount;
                if (remaining == 0) break;
            }
            if (remaining != 0 || target < 0)
                throw new EcsRecoveryException($"Reconcile original earnings before adjusting deposit {row.TD_Id}.");
        }
    }

    private readonly List<EcsInterestEvent> memberEvents = [];

    public async Task PrepareMemberAsync(string branch, decimal member, DateTime date, List<Deposit_Trn> rows,
        EcsRecoveryIdAllocator allocator)
    {
        var day = DateOnly.FromDateTime(date);
        var repo = work.DepositInterest;
        var fresh = rows.Where(t => t.Interest_Calculated_Amount != 0).ToList();
        if (fresh.Count == 0 || await repo.CutoverAsync(branch,day) == null) return;
        var streams = (await repo.StreamsAsync(branch,member)).Where(c => c.Product == "D").ToDictionary(c => c.Account_Id);
        var book = await repo.MembersAsync(branch,date,member);
        foreach (var row in fresh)
        {
            var id = row.Deposit_Id;
            var c = streams[id];
            EcsDepositInterestHandler.ValidateStream(c,day);
            var rule = MemberDepositRule.Read(c,book.Schemes[id].Interest_Calculation_Period);
            var steps = EcsDailyDepositInterest.Member(rule,c,book.Rows.Where(t => t.Deposit_Id == id),book.Rates[id],day).ToList();
            if (steps.Sum(s => s.Amount) != (decimal)row.Interest_Calculated_Amount)
                throw new EcsRecoveryException("Member deposit interest changed before approval.");
            // Preserve the one authorised payment. Each additional earning has its own ledger key.
            bool first = true;
            foreach (var step in steps)
            {
                Deposit_Trn? ledger = null;
                if (step.Amount > 0)
                {
                    ledger = row;
                    if (!first)
                    {
                        ledger = new Deposit_Trn { BrCode=branch, Mem_Id=member, Deposit_Id=id, Trn_Date=date,
                            Trn_Id=allocator.NextDepositTrnId(), Trn_SlNo=allocator.NextDepositTrnSlNo(member,id),
                            Status="I", Is_Active=true, Voc_Id=row.Voc_Id, Yr_Id=row.Yr_Id, Usr_Id=row.Usr_Id };
                        rows.Add(ledger);
                    }
                    ledger.Interest_Calculated_Amount=(double)step.Amount;
                    ledger.Interest_Calculated_Date=step.End.ToDateTime(TimeOnly.MinValue);
                    first=false;
                }
                memberEvents.Add(new EcsInterestEvent
                {
                    BrCode=branch, Stream_Id=c.Stream_Id, Head=c.Head, BusinessDate=day, Yr_Id=row.Yr_Id,
                    Usr_Id=row.Usr_Id, Source="settlement", Rule_Version=c.Rule_Version,
                    Source_Ref=$"{row.Trn_Id}/{step.End:yyyyMMdd}", Kind=ledger==null ? "checkpoint" : "earning",
                    Period_Start=step.Start, Period_End=step.End, Anchor_Date=step.Anchor, Due_Date=day,
                    Amount=step.Amount, Exact_Target=step.Exact, Posted_Target=step.Target, Inputs=step.Inputs,
                    Ledger_Type=ledger==null ? null : "deposit_trn", Ledger_Id=ledger?.Trn_Id
                });
            }
        }
    }

    public async Task SaveAsync()
    {
        if (links.Count == 0 && memberEvents.Count == 0) return;
        await work.CompleteAsync();
        foreach (var (e,row) in links) e.Ledger_Id=row.TDTrn_Id;
        if (links.Count > 0)
        {
            work.DepositInterest.Stage(links.Select(l => l.Event));
            await work.CompleteAsync();
        }
        foreach (var e in memberEvents)
        {
            work.DepositInterest.Stage(new[] { e });
            await work.CompleteAsync();
        }
    }
}
