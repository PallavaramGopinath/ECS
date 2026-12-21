using System.Collections.Concurrent;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

// Confirmation is disposable. The durable idempotency key is branch + business date.
public sealed class DayEndConfirmations
{
    private readonly ConcurrentDictionary<Guid,(DayEndFacts Facts, DateTime Until)> pending = new();

    public string Issue(DayEndFacts facts,DateTime now)
    {
        foreach(var pair in pending.Where(x=>x.Value.Until<=now))
            pending.TryRemove(pair.Key,out _);
        var key=Guid.NewGuid();
        pending[key]=(facts,now.AddMinutes(5));
        return key.ToString("N");
    }

    public bool Consume(string? token, DayEndFacts facts,DateTime now) =>
        Guid.TryParseExact(token,"N",out var key) && pending.TryRemove(key,out var entry)
            && entry.Until>now && entry.Facts==facts;

    public void Discard(string? token)
    {
        if (Guid.TryParseExact(token,"N",out var key)) pending.TryRemove(key,out _);
    }
}

public partial class CalendarHandler
{
    private static readonly DayEndConfirmations Confirmations=new();
    private EcsFinalDemandRepository CloseRepo=>_unitOfWork.FinalDemand;

    public async Task<DayEndResult?> CompletedAsync(string branch, DateOnly day)
    {
        var s=await CloseRepo.CompletedAsync(branch,day);
        return s==null ? null : new(s.BrCode,s.BusinessDate,s.Yr_Id,s.Usr_Id,s.Cutoff,s.Completed_At,s.Outcome,
            s.Account_Count,s.Payable_Total,s.Receivable_Total,s.Replaced_Id,s.Final_Id,s.Due_Date,s.Next_Date,
            s.Member_Count,s.Office_Count,s.Gross,s.Excluded,s.Projected,s.Salary_Total,s.Annual_Yr_Id,
            s.Head_Counts,s.Year_Reconciliation,s.Payable_Ordinary,s.Payable_Penal,s.Payable_Correction,
            s.Receivable_Ordinary,s.Receivable_Penal,s.Receivable_Correction);
    }

    private async Task<bool> ManagedAsync(DtoDayProcess p) =>
        await _unitOfWork.DepositInterest.CutoverAsync(p.BrCode!,DateOnly.FromDateTime(p.ProcessDate))!=null
        && await _interest.IsEcs(p.BrCode!);

    public async Task<DayEndPreview> PreviewCloseAsync(DtoDayProcess process)
    {
        var done=await CompletedAsync(process.BrCode!,DateOnly.FromDateTime(process.ProcessDate));
        if (done!=null || !await ManagedAsync(process)) return new(null,null,done);
        var facts=await FactsAsync(process);
        return new(facts,Confirmations.Issue(facts,DateTime.UtcNow),null);
    }

    public static bool ValidateCalendar(DtoDayProcess process,List<Business_Day> days)
    {
        var date=process.ProcessDate;
        if (process.Created_By<=0 || process.YrId<=0 || date!=date.Date || days.Count==0 ||
            days[0].Calendar_Status!="B" || days.Count!=DateTime.DaysInMonth(date.Year,date.Month)-date.Day+1 ||
            days.Where((c,i)=>c.BrCode!=process.BrCode || c.Calendar_Delete || c.Calendar_Date!=date.AddDays(i) ||
                c.Yr_Id!=process.YrId || i>0 && c.Calendar_Status is not ("H" or "N")).Any())
            throw new InvalidOperationException($"Reconcile the open day, calendar or financial year for {date:dd-MM-yyyy}. No matching completion found.");
        return days.Skip(1).All(c=>c.Calendar_Status=="H");
    }

    private async Task<DayEndFacts> FactsAsync(DtoDayProcess p)
    {
        var branch=p.BrCode!;
        var date=p.ProcessDate;
        var calendar=await CloseRepo.CalendarAsync(branch,date);
        var closing=ValidateCalendar(p,calendar);
        await CloseRepo.CheckYearAsync(branch,date,p.YrId);
        var period=closing ? await CloseRepo.PeriodAsync(branch,date,false) : null;
        var version=period?.Preliminary is decimal id ?
            (await _unitOfWork.EcsDemand.GetLiveMastersAsync(branch,int.MaxValue)).Single(m=>m.Demand_Id==id).Ecs41_Version : null;
        decimal? dueYear=null;
        if (period!=null)
        {
            dueYear=await CloseRepo.YearAsync(branch,period.Due);
            await CloseRepo.CheckYearAsync(branch,period.Due,dueYear.Value);
        }
        return new(branch,date,p.YrId,p.Created_By,closing ? calendar[^1].Calendar_Date : date,
            closing,closing && date.Month==3,period?.Due,period?.Preliminary,version,calendar[0].Calendar_Id,
            string.Join(",",calendar.Select(c=>$"{c.Calendar_Id}/{c.Calendar_Status}")),
            dueYear);
    }

    public static List<string> Blockers(CloseStaging batch)
    {
        var errors=new List<string>(batch.Issues);
        var details=batch.Details.ToLookup(x=>x.Staging_Id);
        var ids=new HashSet<decimal>();
        foreach(var m in batch.Masters)
        {
            var rows=details[m.Staging_Id].ToList();
            string? reason=m.Staging_Status switch
            {
                "I"=>"unfinished Maker draft",
                "M"=>"awaiting Checker approval",
                "V" or "R"=>null,
                _=>"unknown staging status"
            };
            if (!ids.Add(m.Staging_Id) || m.Staging_Status=="V" && rows.Count==0 ||
                rows.Any(d=>d.BrCode!=m.BrCode || d.Staging_Status!=m.Staging_Status ||
                    d.Created_Date.Date!=m.Created_Date.Date || d.Voc_Id>0 && m.Voc_Id>0 && d.Voc_Id!=m.Voc_Id))
                reason="inconsistent staging master and details";
            if (m.Staging_Status=="R" && (batch.Vouchers.Contains(m.Voc_Id??0) ||
                rows.Any(d=>batch.Vouchers.Contains(d.Voc_Id??0)))) reason="rejected transaction still has a voucher";
            if (m.Staging_Status=="V" && rows.Any(d=>d.Receipt_Amount!=0 || d.Payment_Amount!=0) &&
                !batch.Vouchers.Contains(m.Voc_Id??0) && !rows.Any(d=>batch.Vouchers.Contains(d.Voc_Id??0)))
                reason="verified transaction has no active voucher";
            if (reason!=null)
                errors.Add($"Staging {m.Staging_Id}, member {m.Member_Id}, accounts {string.Join(",",rows.Select(d=>d.Related_Account_Id).Distinct())}, receipt {rows.Sum(d=>d.Receipt_Amount):N2}, payment {rows.Sum(d=>d.Payment_Amount):N2} — {reason}.");
        }
        errors.AddRange(batch.Details.Where(d=>!ids.Contains(d.Staging_Id))
            .Select(d=>$"Orphan detail {d.Id}, staging {d.Staging_Id}, account {d.Related_Account_Id}."));
        return errors;
    }
}
