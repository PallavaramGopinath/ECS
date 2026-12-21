using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public sealed record OpeningPortion(DateOnly Start,DateOnly End,DateOnly Due,DateOnly? Overdue,
    decimal Amount,string Reference);
public sealed record OpeningApproval(string Branch,DateOnly AsOf,CutoverHead Key,string Fingerprint,
    decimal Unpaid,decimal Due,DateOnly Anchor,decimal Exact,decimal Target,JsonElement Inputs,
    List<OpeningPortion> Portions,string Reference,decimal Preparer,DateTimeOffset Prepared,
    decimal Reviewer,DateTimeOffset Reviewed);
public sealed record OpeningDraft(CutoverHead Key,string Fingerprint,decimal Calculated,decimal Settled,
    decimal[] SourceIds,EcsInterestCoverage? Coverage,List<EcsInterestEvent> Events,List<string> Issues)
{
    public decimal Raw=>Calculated-Settled;
    public decimal? Unreleased=>Coverage?.Opening_Unpaid-Coverage?.Opening_Due;
    public decimal? Overdue=>Coverage==null?null:Events.Where(e=>e.Overdue_Date<=Coverage.Opening_Date).Sum(e=>e.Amount);
    public bool Prepared=>Coverage!=null && Issues.Count==0;
}

// Detached review outputs only. Identity values belong to the database during a separate import.
public static class EcsOpeningPreparation
{
    public static IEnumerable<LegacyMovement> PenaltyRows(IEnumerable<Loan_Trn> rows)=>rows.Select(t=>
        new LegacyMovement(t.Trn_Id,DateOnly.FromDateTime(t.Trn_Date),(decimal)t.PICalc_Amt,
            (decimal)t.PIColl_Amt,t.PICalc_Date is DateTime d?DateOnly.FromDateTime(d):null));

    public static bool IsCollection(EcsInterestCoverage c)
    {
        if(string.IsNullOrWhiteSpace(c.Inputs)) return false;
        using var doc=JsonDocument.Parse(c.Inputs);
        return doc.RootElement.TryGetProperty("collectionOnly",out var v) && v.ValueKind==JsonValueKind.True;
    }

    public static List<OpeningApproval> Reviews(string? evidence)
    {
        using var doc=JsonDocument.Parse(evidence??"{}");
        if(!doc.RootElement.TryGetProperty("opening_reviews",out var reviews)) return [];
        var list=reviews.Deserialize<List<OpeningApproval>>() ?? throw new JsonException("Missing opening reviews.");
        if(list.Any(r=>r==null || r.Key==null) || list.DistinctBy(r=>r.Key).Count()!=list.Count)
            throw new InvalidOperationException("Invalid or duplicate opening review.");
        return list;
    }

    public static OpeningDraft Prepare(string branch,DateOnly day,decimal year,CutoverHead key,
        IEnumerable<LegacyMovement> history,ProductRule? rule,OpeningApproval? approval)
    {
        var rows=history.Where(x=>x.Day<day && (x.Calculated!=0 || x.Paid!=0)).OrderBy(x=>x.Id).ToList();
        var version=key.Product=="LOAN"?"loan-41a-v1":"deposit-41a-v1";
        var stamp=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {branch,day,year,key,version,rule,rows})));
        List<string> errors=[];
        var draft=new OpeningDraft(key,stamp,rows.Sum(x=>x.Calculated),rows.Sum(x=>x.Paid),
            rows.Select(x=>x.Id).ToArray(),null,[],errors);
        if(draft.Raw<0) errors.Add("Signed credit requires accounting resolution.");
        if(rows.Any(x=>x.Id<=0 || x.Calculated!=decimal.Round(x.Calculated,2) || x.Paid!=decimal.Round(x.Paid,2))
            || draft.SourceIds.Distinct().Count()!=rows.Count) errors.Add("Review precision or duplicate transaction.");
        if(approval==null) { errors.Add("Missing independent opening review."); return draft; }
        var a=approval;
        if(a.Branch!=branch || a.Key!=key || a.AsOf!=day || a.Fingerprint!=stamp || a.Unpaid!=draft.Raw ||
            a.Reviewer<=0 || a.Preparer<=0 || a.Reviewer==a.Preparer || a.Prepared==default ||
            a.Reviewed<a.Prepared || a.Reviewed>DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(a.Reference) ||
            a.Inputs.ValueKind!=JsonValueKind.Object || year<=0 || a.Anchor==default || a.Anchor>day ||
            a.Portions==null || a.Portions.Any(x=>x==null || x.Start==default || x.Start<a.Anchor || x.Due==default ||
                x.End>day || x.Amount!=decimal.Round(x.Amount,2) || string.IsNullOrWhiteSpace(x.Reference)) ||
            a.Portions.DistinctBy(x=>x.Reference).Count()!=a.Portions.Count)
            errors.Add("Missing, stale or invalid opening evidence.");
        if(rule!=null && (rule.Treatment!="collection-only" || key.Product!="LOAN" || key.Head!="penal" ||
            rule.Branch!=branch || rule.Member!=key.Member || rule.Account!=key.Account || rule.From>day ||
            rule.Through<day || rule.Head!=key.Head || rule.Product!=key.Product || rule.Direction!="receivable" ||
            a.Unpaid<=0 || a.Unpaid!=a.Due || a.Exact!=0 || a.Target!=0 || rule.Reviewer!=a.Reviewer))
            errors.Add("Invalid historical collection-only evidence.");
        if(errors.Count>0) return draft;
        var inputs=JsonNode.Parse(a.Inputs.GetRawText())!.AsObject();
        inputs["sourceIds"]=JsonSerializer.SerializeToNode(draft.SourceIds);
        inputs["collectionOnly"]=rule!=null;
        inputs["openingReview"]=JsonSerializer.SerializeToNode(a);
        var c=new EcsInterestCoverage { BrCode=branch,Product=key.Product,Account_Id=key.Account,Member_Id=key.Member,
            Head=key.Head,Direction=key.Product=="LOAN"?"receivable":"payable",Opening_Date=day,First_Uncovered=day,
            Anchor_Date=a.Anchor,Opening_Unpaid=a.Unpaid,Opening_Due=a.Due,Rule_Version=version,
            Inputs=inputs.ToJsonString(),Exact_Accumulated=a.Exact,Posted_Target=a.Target,
            Reconciled_By=a.Reviewer,Reconciled_At=DateTime.SpecifyKind(a.Reviewed.UtcDateTime,DateTimeKind.Unspecified) };
        var events=a.Portions!.OrderBy(x=>x.Start).Select((x,i)=>new EcsInterestEvent {
            BrCode=branch,Event_Id=-(i+1),Head=key.Head,Kind="opening",Source="legacy",Source_Ref=x.Reference,
            Period_Start=x.Start,Period_End=x.End,Due_Date=x.Due,Overdue_Date=x.Overdue,Amount=x.Amount,
            BusinessDate=day,Anchor_Date=a.Anchor,Yr_Id=year,Usr_Id=a.Preparer,Rule_Version=version,
            Inputs=JsonSerializer.Serialize(new {a.Reference,stamp}),Posted_Target=a.Target,Exact_Target=a.Exact
        }).ToList();
        errors.AddRange(EcsCutoverReadiness.Reconcile(branch,key,day,rows,c,events).Issues);
        return errors.Count==0 ? draft with { Coverage=c,Events=events } : draft;
    }

    public static bool Same(OpeningDraft draft,EcsInterestCoverage c,IEnumerable<EcsInterestEvent> events)
    {
        static object Part(EcsInterestEvent e)=>new {e.BrCode,e.Head,e.BusinessDate,e.Period_Start,e.Period_End,
            e.Due_Date,e.Overdue_Date,e.Amount,e.Source_Ref,e.Yr_Id,e.Usr_Id,e.Anchor_Date,e.Rule_Version,e.Kind,e.Source};
        var d=draft.Coverage;
        return draft.Prepared && d!=null && c.BrCode==d.BrCode && CutoverHead.Of(c)==draft.Key &&
            c.Direction==d.Direction && c.Rule_Version==d.Rule_Version && c.Reconciled_By==d.Reconciled_By &&
            c.Reconciled_At.HasValue && c.Opening_Date==d.Opening_Date && c.Anchor_Date==d.Anchor_Date &&
            c.First_Uncovered==d.First_Uncovered && c.Exact_Accumulated==d.Exact_Accumulated &&
            c.Posted_Target==d.Posted_Target && c.Opening_Unpaid==d.Opening_Unpaid && c.Opening_Due==d.Opening_Due &&
            JsonNode.DeepEquals(JsonNode.Parse(c.Inputs),JsonNode.Parse(d.Inputs)) &&
            events.All(e=>e.Stream_Id==c.Stream_Id) &&
            events.OrderBy(x=>x.Period_Start).Select(Part).SequenceEqual(draft.Events.Select(Part));
    }

    public static void ValidateCollection(DailyLoanAccount account,EcsInterestCoverage c,List<EcsInterestEvent> events,
        List<Loan_Trn> rows,DateOnly cutover,DateOnly day)
    {
        var rule=account.CollectionRule;
        if(rule==null || rule.Scheme!=account.Loan.Scheme_Id || account.Scheme?.PI_Application is not (0 or 1) ||
            rule.Through<day || day<cutover || !IsCollection(c) || events.Count==0)
            throw new InvalidOperationException("Unverified collection-only stream.");
        using var doc=JsonDocument.Parse(c.Inputs);
        var approval=doc.RootElement.GetProperty("openingReview").Deserialize<OpeningApproval>();
        var draft=Prepare(c.BrCode,cutover,events[0].Yr_Id,CutoverHead.Of(c),PenaltyRows(rows),rule,approval);
        if(!Same(draft,c,events)) throw new InvalidOperationException("Historical penalty opening changed.");
    }
}
