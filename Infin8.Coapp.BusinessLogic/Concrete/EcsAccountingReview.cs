using System.Security.Cryptography;
using System.Text.Json;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public sealed record AccountingResolution(string Branch,DateOnly AsOf,CutoverHead Key,string Fingerprint,
    decimal Prior,decimal CorrectionId,decimal Voucher,decimal LegId,string Action,string OriginalReference,
    string CorrectionReference,decimal Preparer,DateTimeOffset Prepared,decimal Reviewer,DateTimeOffset Reviewed);
public sealed record AccountingCase(CutoverHead Key,string Owner,string Action,string State,string Fingerprint,
    decimal Calculated,decimal Settled,List<AccountingMovement> Sources,AccountingResolution? Decision)
{
    public decimal Balance=>Calculated-Settled;
    public bool Blocking=>State is not ("corrected" or "collection-only");
}

public sealed class EcsAccountingReview(string branch,DateOnly day)
{
    public string Branch=>branch;
    public DateOnly AsOf=>day;
    public List<AccountingCase> Cases { get; }=[];
    public List<string> Issues { get; }=[];
    public static List<AccountingResolution> Read(string? evidence)
    {
        using var doc=JsonDocument.Parse(evidence??"{}");
        if(!doc.RootElement.TryGetProperty("accounting_resolutions",out var entries)) return [];
        var list=entries.Deserialize<List<AccountingResolution>>() ?? throw new JsonException("Invalid accounting records.");
        if(list.Any(d=>d==null || d.Key==null) || list.DistinctBy(d=>d.Key).Count()!=list.Count ||
            list.DistinctBy(d=>(d.Voucher,d.LegId)).Count()!=list.Count ||
            list.DistinctBy(d=>(d.Key.Product,d.Key.Head,d.CorrectionId)).Count()!=list.Count)
            throw new InvalidOperationException("Duplicate accounting decision, correction or voucher leg.");
        return list;
    }

    public static string Fingerprint(string branch,CutoverHead key,IEnumerable<AccountingMovement> rows)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {branch,key,rows=rows.OrderBy(r=>r.Day).ThenBy(r=>r.Id)})));

    private bool Verified(AccountingResolution d,List<AccountingMovement> rows,List<LegacyLeg> legs)
    {
        var k=d.Key;
        if(d.Branch!=branch || d.AsOf!=day || d.Prior==0 || decimal.Round(d.Prior,2)!=d.Prior ||
            d.Preparer<=0 || d.Reviewer<=0 || d.Preparer==d.Reviewer || d.Prepared==default ||
            d.Prepared>d.Reviewed || d.Reviewed>DateTimeOffset.UtcNow ||
            string.IsNullOrWhiteSpace(d.OriginalReference) || string.IsNullOrWhiteSpace(d.CorrectionReference) ||
            d.Action is not ("refund" or "transfer" or "correction") || d.CorrectionId<=0 ||
            d.Voucher<=0 || d.LegId<=0 || d.Voucher==BranchScopedId.Floor(branch)) return false;
        var prior=rows.Where(r=>r.Id!=d.CorrectionId).ToList();
        if(rows.Count!=prior.Count+1 || prior.Count==0 || d.Fingerprint!=Fingerprint(branch,k,prior) ||
            prior.Sum(r=>r.Increase-r.Decrease)!=d.Prior) return false;
        var r=rows.Single(t=>t.Id==d.CorrectionId);
        if(r.Voucher!=d.Voucher || r.Day>=day || prior.Any(p=>p.Day>r.Day || p.Voucher==r.Voucher) ||
            r.Ledger<=0 || r.Ledger==BranchScopedId.Floor(branch) || r.Increase-r.Decrease!=-d.Prior ||
            r.Increase<0 || r.Decrease<0 || r.Increase*r.Decrease!=0) return false;
        var batch=legs.Where(v=>v.Voucher==d.Voucher).ToList();
        if(batch.Any(v=>!v.Valid || v.Branch!=branch || v.Year!=r.Year || v.Day!=r.Day ||
            v.Debit<0 || v.Credit<0 || (v.Debit>0)==(v.Credit>0)) ||
            batch.DistinctBy(v=>v.LegId).Count()!=batch.Count || batch.Sum(v=>v.Debit-v.Credit)!=0) return false;
        var debit=(k.Product=="LOAN" || k.Head=="penal") ? -d.Prior : d.Prior;
        var floor=BranchScopedId.Floor(branch);
        return batch.Count(v=>v.Ledger==r.Ledger)==1 && batch.Any(v=>v.LegId==d.LegId && v.Ledger==r.Ledger &&
            v.Debit-v.Credit==debit && (v.Member==0 || v.Member==floor || v.Member==k.Member) &&
            (v.Loan==0 || v.Loan==floor || k.Product=="LOAN" && v.Loan==k.Account));
    }

    public void Evaluate(List<AccountingMovement> movements,List<AccountingResolution> decisions,
        List<LegacyLeg> legs,IEnumerable<CutoverHead> reviewedCollections)
    {
        var reviews=decisions.ToDictionary(d=>d.Key);
        var carry=reviewedCollections.ToHashSet();
        foreach(var g in movements.GroupBy(m=>new CutoverHead(m.Product,m.Member,m.Account,m.Head)))
        {
            var k=g.Key;
            var rows=g.ToList();
            var gross=g.Sum(x=>x.Increase);
            var paid=g.Sum(x=>x.Decrease);
            var balance=gross-paid;
            var inactive=g.Any(x=>x.Inactive);
            var discontinued=g.Any(x=>x.Discontinued);
            reviews.Remove(k,out var d);
            if(d==null && (balance==0 || balance>0 && !inactive && !discontinued)) continue;
            var owner=k.Product=="LOAN" ? (k.Head=="penal"?"scheme owner":"loan operations") :
                inactive?"savings operations":"deposit operations";
            var action=inactive?"trace-transfer":Math.Abs(balance)<0.01m?"verify-precision":
                discontinued && balance>0?"verify-historical-dues":k.Product=="D" && k.Head=="ordinary"?
                "verify-entitlement":"investigate-credit";
            var state=d!=null ? (Verified(d,rows,legs)?"corrected":"stale") :
                discontinued && balance>0 && carry.Contains(k)?"collection-only":"unresolved";
            var item=new AccountingCase(k,owner,d?.Action??action,state,Fingerprint(branch,k,rows),gross,paid,rows,d);
            Cases.Add(item);
            if(item.Blocking) Issues.Add($"{k} {state} {balance}. {owner} / {item.Action}.");
        }
        foreach(var k in reviews.Keys) Issues.Add($"Missing source for accounting resolution {k}.");
    }
}
