using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyDepositInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class EcsDepositInterestHandler
{
    private const string DailyRule = "deposit-41a-v1";
    private record Planned(EcsInterestCoverage Coverage, DepositAccrual Step, TermDeposit_Trn? Term, Deposit_Trn? Member);

    private static DepositInterestLine DailyLine(Account a, IEnumerable<TermDeposit_Trn> rows, DateTime through)
    {
        var total = a.Calculated;
        var pos = Position(a.Master,a.Scheme.TDSchemeType!,DateOnly.FromDateTime(through),total,a.Paid);
        var start = new DateTime(through.Year - (through.Month < 4 ? 1 : 0),4,1);
        var year = rows.Where(t => t.Trn_Date >= start).ToList();
        return a.Line(through.AddDays(1),[]) with
        {
            Calculated=total, Earned=total, Applied=pos.Applied?.ToDateTime(TimeOnly.MinValue) ?? a.Applied,
            Payable=Math.Min(total-a.Paid,pos.Due), Unreleased=pos.Unreleased,
            OpeningUnpaid=rows.Where(t => t.Trn_Date < start).Sum(t => (decimal)t.InterestCalculatedAmount-(decimal)t.InterestPaidAmount),
            PeriodEarnings=year.Sum(t => Math.Max(0,(decimal)t.InterestCalculatedAmount)),
            Adjustments=year.Sum(t => Math.Min(0,(decimal)t.InterestCalculatedAmount)),
            PeriodPaid=year.Sum(t => (decimal)t.InterestPaidAmount)
        };
    }

    internal static void ValidateStream(EcsInterestCoverage c, DateOnly day)
    {
        if (c.Direction != "payable" || c.Reconciled_By == null || c.Reconciled_At == null ||
            c.First_Uncovered > day || c.Rule_Version != DailyRule)
            throw new InvalidOperationException($"Review {c.Product} coverage for {c.BrCode}/{c.Member_Id}/{c.Account_Id}.");
    }

    private async Task CloseDailyAsync(DtoDayProcess process, DepositBook book, bool closing)
    {
        var branch = process.BrCode!;
        var date = process.ProcessDate.Date;
        var day = DateOnly.FromDateTime(date);
        var end = EcsDailyLoanInterest.ExclusiveEnd(day,closing);
        bool annual = closing && day.Month == 3;
        var streams = (await Repository.StreamsAsync(branch)).ToDictionary(c => (c.Product,c.Member_Id,c.Account_Id));
        var bands = await work.EcsRdReceipt.GetPenalTemplatesAsync(book.Accounts.Select(m => (decimal)m.TDScheme_Id).Distinct(),branch);
        List<Planned> plan = [];
        List<EcsInterestCoverage> created = [];
        foreach (var m in book.Accounts)
        {
            if (!book.Schemes.TryGetValue(m.TDScheme_Id,out var scheme))
                throw new EcsRecoveryException($"Missing scheme for {m.TD_Id}.");
            if (scheme.TDSchemeType is not ("F" or "C" or "R")) continue;
            var a = new Account(book,m,scheme,date);
            if (a.Warning != null) throw new EcsRecoveryException(a.Warning);
            var rows = book.Rows[m.TD_Id];
            var product = Product(scheme.TDSchemeType);
            if (!streams.TryGetValue((product,m.Mem_Id,m.TD_Id),out var c))
            {
                if (m.TD_OE || m.ValueDate.Date != date || m.AccountOpenDate.Date != date ||
                    a.Calculated != 0 || a.Paid != 0 || !rows.Any(t => !t.TD_OE && t.DepositReceiptAmount > 0 && t.Trn_Date.Date == date))
                    throw new EcsRecoveryException($"Missing {product} opening coverage for {m.TD_Id}.");
                c = new() { BrCode=branch, Product=product, Member_Id=m.Mem_Id, Account_Id=m.TD_Id, Head="ordinary",
                    Direction="payable", Opening_Date=day, First_Uncovered=day, Anchor_Date=day, Rule_Version=DailyRule,
                    Reconciled_By=process.Created_By, Reconciled_At=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified),
                    Inputs=JsonSerializer.Serialize(new { m.TDScheme_Id,a.Method }) };
                created.Add(c);
            }
            ValidateStream(c,day);
            if (a.Calculated != c.Posted_Target || a.Paid > a.Calculated || rows.Any(t => t.DepositPaidAmount != 0)
                || product != "RD" && rows.Sum(t => (decimal)t.DepositReceiptAmount) != (decimal)m.DepositAmount)
                throw new EcsRecoveryException($"Reconcile {product} {m.TD_Id} with verified principal and earnings.");
            var steps = Term(m,scheme.TDSchemeType,a.Method=="legacy",rows,c,end,bands).ToList();
            foreach (var step in steps)
                plan.Add(new(c,step,step.Amount == 0 ? null : new TermDeposit_Trn { TD_Id=m.TD_Id,
                    InterestCalculatedAmount=(double)step.Amount,
                    InterestAppliedDate=step.End == step.Due && step.Due <= day ? step.Due.ToDateTime(TimeOnly.MinValue) : null },null));
        }

        var deposits = await Repository.MembersAsync(branch,date);
        var rules=await Repository.ActiveRulesAsync(branch,day);
        var history = (await Repository.EventsAsync(branch,streams.Values.Where(c => c.Product=="D")
            .Select(c => c.Stream_Id).ToArray(),day)).ToLookup(e => e.Stream_Id);
        foreach (var group in deposits.Rows.GroupBy(t => (t.Mem_Id,t.Deposit_Id)))
        {
            var (member,id) = group.Key;
            var principal = group.Sum(t => (decimal)t.Receipt_Amount-(decimal)t.Paid_Amount);
            var booked = group.Sum(t => (decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount);
            if (principal == 0 && booked == 0) continue;
            if (!deposits.Schemes.TryGetValue(id,out var scheme) || principal < 0 || booked < 0)
                throw new EcsRecoveryException($"Review member {member} deposit {id}.");
            if (!book.Ledgers.Contains(scheme.Led_Id)) throw new EcsRecoveryException($"Missing principal ledger for {id}.");
            if (rules.MemberExempt(branch,member,id,day,end.AddDays(-1),group,deposits.Rates[id],
                streams.ContainsKey(("D",member,id)))) continue;
            if (!streams.TryGetValue(("D",member,id),out var c))
            {
                throw new EcsRecoveryException($"Missing reviewed scheme and coverage for member {member} deposit {id}.");
            }
            ValidateStream(c,day);
            if (!book.Ledgers.Contains(scheme.Interest_Led_id) || !book.Ledgers.Contains(scheme.Led_Id))
                throw new EcsRecoveryException($"Check ledger mappings for deposit {id}.");
            var rule = MemberDepositRule.Read(c,scheme.Interest_Calculation_Period);
            var steps = Member(rule,c,group,deposits.Rates[id],end).ToList();
            var payments = group.Where(t => DateOnly.FromDateTime(t.Trn_Date) >= c.Opening_Date)
                .Sum(t => (decimal)t.Interest_Paid_Amount);
            var pos = MemberPosition(c,history[c.Stream_Id],end.AddDays(-1),payments,steps,false);
            if (pos.Due+pos.Unreleased != booked+pos.Fresh)
                throw new EcsRecoveryException($"Reconcile deposit {id} earnings for member {member}.");
            foreach (var step in steps)
                plan.Add(new(c,step,null,step.Amount == 0 ? null : new Deposit_Trn { Deposit_Id=id, Mem_Id=member,
                    Trn_Date=date, Status="I", Interest_Calculated_Amount=(double)step.Amount,
                    Interest_Calculated_Date=step.End.ToDateTime(TimeOnly.MinValue), Usr_Id=process.Created_By,Yr_Id=process.YrId }));
        }

        work.DepositInterest.Stage(created);
        await Repository.RecordAsync(branch,date,process.Created_By,process.YrId,plan.Select(x => x.Term).OfType<TermDeposit_Trn>().ToList());
        await Repository.RecordMembersAsync(branch,plan.Select(x => x.Member).OfType<Deposit_Trn>().ToList());
        await work.CompleteAsync();
        // The AFTER INSERT guard reads the posted ledger and advances each stream in order.
        var events = plan.Select(x => new EcsInterestEvent
        {
            BrCode=branch, Stream_Id=x.Coverage.Stream_Id, BusinessDate=day, Yr_Id=process.YrId, Usr_Id=process.Created_By,
            Head="ordinary", Kind=x.Step.Amount == 0 ? "checkpoint" : "earning", Rule_Version=DailyRule,
            Source="day_end", Source_Ref=$"{x.Step.Start:yyyyMMdd}/{x.Step.End:yyyyMMdd}",
            Period_Start=x.Step.Start, Period_End=x.Step.End, Anchor_Date=x.Step.Anchor, Due_Date=x.Step.Due,
            Amount=x.Step.Amount, Exact_Target=x.Step.Exact, Posted_Target=x.Step.Target, Inputs=x.Step.Inputs,
            Ledger_Type=x.Term != null ? "termdeposit_trn" : x.Member != null ? "deposit_trn" : null,
            Ledger_Id=x.Term?.TDTrn_Id ?? x.Member?.Trn_Id
        }).ToList();
        foreach (var batch in events.GroupBy(e => e.Stream_Id).SelectMany(g => g.Select((e,i) => (e,i))).GroupBy(x => x.i))
        {
            work.DepositInterest.Stage(batch.Select(x => x.e));
            await work.CompleteAsync();
        }
        await work.DepositInterest.VerifyAsync(branch,events);
        if (annual)
        {
            var snapshot = await DailyScheduleAsync(branch,date,new DateTime(date.Year,3,31),
                await Repository.ReadAsync(branch,date,historical:true),process.YrId);
            var mismatch=snapshot.Balances().FirstOrDefault(x=>!x.Balanced);
            if (mismatch!=null)
                throw new EcsRecoveryException($"Reconcile {mismatch.Product} {mismatch.Member}/{mismatch.Account} before March close. {mismatch.Warning}");
            Repository.Save(new AnnualDepositSchedule { BrCode=branch, Yr_Id=process.YrId, Usr_Id=process.Created_By,
                BusinessDate=date, Ecs41_Schema_Version=1, Payload=JsonSerializer.Serialize(snapshot) });
            await work.CompleteAsync();
        }
    }
}
