using System.Text.Json;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public record CutoverHead(string Product,decimal Member,decimal Account,string Head)
{
    public static CutoverHead Of(EcsInterestCoverage c)=>new(c.Product,c.Member_Id,c.Account_Id,c.Head);
    public override string ToString()=>$"{Product}/{Member}/{Account}/{Head}";
}
public record LegacyMovement(decimal Id,DateOnly Day,decimal Calculated,decimal Paid,DateOnly? Stamp);
public record OpeningReview(CutoverHead Key, decimal Calculated,decimal Paid,decimal? Reviewed,
    decimal? Due,DateOnly? FirstUncovered,List<string> Issues)
{
    public List<decimal> FractionalPaiseIds { get; init; }=[];
    public decimal Ledger=>Calculated-Paid;
    public decimal? Difference=>Ledger-Reviewed;
    public bool Matched=>Issues.Count==0 && Difference==0;
}

public static class EcsCutoverReadiness
{
    public static List<string> Evidence(Ecs41Cutover? registration,DateOnly day,int heads,int precision)
    {
        List<string> errors=[];
        if(registration==null) return ["No disabled registration or review evidence."];
        if(registration.Enabled || registration.Cutover_Date!=day) errors.Add("Check disabled status and cutover date.");
        if(registration.Expected_Heads!=heads) errors.Add($"Expected head count differs from independent inventory {heads}.");
        if(registration.Reviewed_By is null or <=0 || registration.Reviewed_At==null) errors.Add("Missing branch reviewer.");
        using var doc=JsonDocument.Parse(registration.Evidence??"{}");
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object) return [..errors,"Invalid evidence object."];
        foreach(var key in new[]{"inventory","ledger_reconciliation","scheme_rules","mappings","shadow_close",
            "calendar","prior_recovery","writer_cutover","backup","signoff"})
            if(!root.TryGetProperty(key,out var value) || value.ValueKind!=JsonValueKind.String ||
                string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Trim() is "false" or "true")
                errors.Add($"Missing review reference for {key}.");
        if(!root.TryGetProperty("future_dated_demand",out var permission) || permission.ValueKind!=JsonValueKind.True)
            errors.Add("Missing explicit future-dated demand approval.");
        if(precision>0 && (!root.TryGetProperty("legacy_precision_review",out var review) ||
            review.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(review.GetString())))
            errors.Add($"Legacy precision review required for {precision} entries.");
        return errors;
    }

    public static OpeningReview Reconcile(string branch,CutoverHead key,DateOnly day,
        IEnumerable<LegacyMovement> history,EcsInterestCoverage? c,IEnumerable<EcsInterestEvent> events)
    {
        // The opening is immediately before the branch's first daily processing day.
        var rows=history.Where(x=>x.Day<day).ToList();
        var earned=rows.Sum(x=>x.Calculated);
        var paid=rows.Sum(x=>x.Paid);
        List<string> issues=[];
        var result=new OpeningReview(key,earned,paid,c?.Opening_Unpaid,c?.Opening_Due,c?.First_Uncovered,issues)
        {
            FractionalPaiseIds=rows.Where(t=>decimal.Round(t.Calculated,2)!=t.Calculated || decimal.Round(t.Paid,2)!=t.Paid)
                .Select(t=>t.Id).ToList()
        };
        if(result.FractionalPaiseIds.Count>0) issues.Add("Review fractional paise in legacy ledger. Raw amounts retained.");
        if(result.Ledger<0) issues.Add("Credit or overpayment requires separate reconciliation.");
        if(rows.GroupBy(x=>x.Id).Any(g=>g.Count()!=1)) issues.Add("Duplicate verified transaction ID.");
        if(c==null)
        {
            issues.Add("Missing opening checkpoint.");
            if(rows.Any(t=>t.Calculated!=0)) issues.Add("Unconfirmed legacy calculation dates and rounding anchor.");
            return result;
        }
        bool loan=key.Product=="LOAN";
        if(c.BrCode!=branch || CutoverHead.Of(c)!=key || c.Direction!=(loan?"receivable":"payable") ||
            c.Rule_Version!=(loan?"loan-41a-v1":"deposit-41a-v1") || c.Reconciled_By is null or <=0 || c.Reconciled_At==null)
            issues.Add("Unreviewed or incompatible stream identity, direction or rule.");
        if(c.Opening_Date>day || c.First_Uncovered<c.Opening_Date || c.First_Uncovered>day ||
            c.Anchor_Date>c.First_Uncovered || c.Opening_Due<0 || c.Opening_Due>c.Opening_Unpaid)
            issues.Add("Invalid opening, coverage, anchor or release boundary.");
        if(result.Difference!=0) issues.Add("Opening unpaid differs from verified ledger.");
        if(key.Product is "FD" or "CC" or "RD" && c.Posted_Target!=earned)
            issues.Add("Term cumulative target differs from recorded calculations.");
        if(rows.Any(t=>t.Day>=c.Opening_Date && (t.Paid!=0 || t.Calculated!=0)))
            issues.Add("Movement after opening checkpoint requires allocation review.");
        var parts=events.ToList();
        if(parts.Any(e=>e.BrCode!=branch || e.Stream_Id!=c.Stream_Id || e.Head!=key.Head ||
            e.Kind!="opening" || e.Source!="legacy" || e.Amount<=0 || e.BusinessDate>day ||
            e.Period_End>c.First_Uncovered || e.Period_Start>=e.Period_End || e.Due_Date==null ||
            loan && (e.Overdue_Date==null || e.Overdue_Date<e.Due_Date) || e.Ledger_Id!=null))
            issues.Add("Invalid legacy allocation, release dates or conflicting daily posting.");
        if(parts.GroupBy(e=>e.Event_Id).Any(g=>g.Count()>1)) issues.Add("Repeated opening event.");
        if(parts.Sum(e=>e.Amount)!=c.Opening_Unpaid || parts.Where(e=>e.Due_Date<=c.Opening_Date).Sum(e=>e.Amount)!=c.Opening_Due)
            issues.Add("Opening periods do not reconcile unpaid and due.");
        var sorted=parts.OrderBy(e=>e.Period_Start).ToList();
        if(sorted.Zip(sorted.Skip(1)).Any(p=>p.First.Period_End>p.Second.Period_Start))
            issues.Add("Opening periods overlap.");
        try
        {
            using var doc=JsonDocument.Parse(c.Inputs);
            var root=doc.RootElement;
            var source=rows.Where(t=>t.Calculated!=0 || t.Paid!=0).Select(t=>t.Id).ToHashSet();
            if(source.Count>0 && (!root.TryGetProperty("sourceIds",out var ids) ||
                ids.ValueKind!=JsonValueKind.Array || !source.SetEquals(ids.EnumerateArray().Select(i=>i.GetDecimal()))))
                issues.Add("Source IDs do not match verified calculations and settlements.");
            if(!root.TryGetProperty("boundary",out var b) || !b.TryGetProperty("reference",out var reference)
                || string.IsNullOrWhiteSpace(reference.GetString()))
                issues.Add("Missing reviewed boundary evidence.");
            else
            {
                var stamp=b.GetProperty("date").Deserialize<DateOnly>();
                var kind=b.GetProperty("meaning").GetString();
                var first=kind switch {
                    "inclusive"=>stamp.AddDays(1), "exclusive"=>stamp,
                    "contractual"=>b.GetProperty("exclusive").Deserialize<DateOnly>(),
                    _=>throw new InvalidOperationException() };
                if(first!=c.First_Uncovered || kind!="contractual" && rows.Any(x=>x.Calculated!=0) &&
                    (!rows.Any(x=>x.Calculated!=0 && x.Stamp==stamp) ||
                     rows.Any(x=>x.Calculated!=0 && (x.Stamp==null || x.Stamp>stamp))))
                    issues.Add("Legacy stamp does not support the first uncovered date.");
            }
            if(loan && decimal.Round(EcsDailyLoanInterest.PriorProduct(c)/36500m,0,MidpointRounding.AwayFromZero)!=c.Posted_Target)
                issues.Add("Loan rounding target disagrees with anchor.");
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentOutOfRangeException)
        { issues.Add("Invalid reviewed source, anchor or date convention."); }
        return result;
    }
}
