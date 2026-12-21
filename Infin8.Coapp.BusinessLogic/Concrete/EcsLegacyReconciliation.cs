using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

// This is a read-only evidence bridge. No allocations are added to the posting tables.
public sealed record LegacyDecision(string Branch,DateOnly AsOf,string Key,string Version,string Fingerprint,
    decimal Amount,string Decision,string Evidence,string Entitlement,decimal PreparedBy,DateTimeOffset PreparedAt,
    decimal ReviewedBy,DateTimeOffset ReviewedAt,decimal? LegId=null);
public sealed record LegacyAllocation(LegacySource Source,decimal? LegId,decimal GroupAmount,bool Matched,
    string Key,string Fingerprint,string State,LegacyDecision? Review,List<string> Reasons)
{
    public string Direction=>Source.Product=="LOAN"?"receivable":"payable";
    public decimal Raw=>Source.Calculated-Source.Paid;
    public decimal Difference=>State=="accepted" ? -Raw : 0;
    public decimal Opening=>Raw+Difference;
}
public sealed record PrecisionCase(LegacyField Source,decimal? Candidate,string Key,string Fingerprint,
    string State,LegacyDecision? Review,decimal? Original)
{
    public decimal? Difference=>Candidate-Original;
    public decimal? AcceptedValue=>State=="accepted"?Candidate:Original;
}
public sealed record PrecisionBalance(string Product,decimal Member,decimal Account,string Head,
    decimal Raw,decimal Difference,List<LegacyMovementTrace> Transactions)
{
    public decimal Opening=>Raw+Difference;
}
public sealed record LegacyTotal(string Product,string Direction,decimal Calculated,decimal Settled,
    decimal Raw,decimal Difference,decimal Opening);

public sealed class EcsLegacyReconciliation(string branch,DateOnly asOf)
{
    public const string Version="41a-9a.2-v1";
    public string Branch=>branch;
    public DateOnly AsOf=>asOf;
    public string RuleVersion=>Version;
    public List<LegacyAllocation> Allocations { get; }=[];
    public List<PrecisionBalance> Balances { get; }=[];
    public List<PrecisionCase> Fields { get; }=[];
    public List<DemandPin> Pins { get; }=[];
    public string? DemandReview { get; private set; }
    public List<LegacyDecision> History { get; }=[];
    public List<string> Issues { get; }=[];
    public IEnumerable<LegacyTotal> Totals=>Allocations.GroupBy(a=>(a.Source.Product,a.Direction))
        .Select(g=>new LegacyTotal(g.Key.Product,g.Key.Direction,g.Sum(a=>a.Source.Calculated),
            g.Sum(a=>a.Source.Paid),g.Sum(a=>a.Raw),g.Sum(a=>a.Difference),g.Sum(a=>a.Opening)));
    private readonly Dictionary<string,LegacyDecision> latest=[];
    private readonly HashSet<string> seen=[];
    private static string Stamp(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private void Read(string? evidence)
    {
        using var doc=JsonDocument.Parse(evidence??"{}");
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object) { Issues.Add("Invalid reconciliation evidence."); return; }
        if(root.TryGetProperty("legacy_precision_review",out var reference) && reference.ValueKind==JsonValueKind.String)
            DemandReview=reference.GetString();
        if(!root.TryGetProperty("reconciliation",out var rows)) return;
        var decisions=rows.Deserialize<List<LegacyDecision>>() ?? throw new JsonException("Invalid reconciliation history.");
        foreach(var d in decisions)
        {
            if(d==null || d.Branch!=branch || string.IsNullOrWhiteSpace(d.Key) ||
                d.Decision is not ("accepted" or "proposed" or "rejected") ||
                latest.TryGetValue(d.Key,out var prior) && d.ReviewedAt<=prior.ReviewedAt)
            {
                Issues.Add("Invalid, cross-branch or duplicate review history.");
                continue;
            }
            History.Add(d);
            latest[d.Key]=d;
        }
    }

    private string State(string key,string stamp,decimal amount,bool eligible,out LegacyDecision? review)
    {
        if(!seen.Add(key)) { Issues.Add($"Duplicate legacy source {key}."); eligible=false; }
        if(!latest.TryGetValue(key,out review)) return eligible?"proposed":"unresolved";
        var d=review;
        if(!eligible || d.AsOf!=asOf || d.Version!=Version || d.Fingerprint!=stamp || d.Amount!=amount ||
            d.PreparedBy<=0 || d.PreparedAt==default || d.ReviewedBy<=0 || d.ReviewedBy==d.PreparedBy ||
            d.ReviewedAt<d.PreparedAt || d.ReviewedAt>DateTimeOffset.UtcNow ||
            string.IsNullOrWhiteSpace(d.Evidence) || string.IsNullOrWhiteSpace(d.Entitlement))
            return "stale";
        return d.Decision;
    }

    private static bool Money(decimal value)=>value>=0 && value<10000000000000000m && decimal.Round(value,2)==value;
    private void Match(List<LegacySource> sources,List<LegacyLeg> vouchers)
    {
        var floor=BranchScopedId.Floor(branch);
        var repeated=sources.GroupBy(s=>(Loan:s.Product=="LOAN",s.RowId)).Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet();
        var ambiguous=sources.GroupBy(s=>(s.Product,s.Account)).Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet();
        var duplicateClaims=latest.Values.Where(d=>d.LegId.HasValue && d.Decision=="accepted")
            .GroupBy(d=>d.LegId!.Value).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var legs=vouchers.ToLookup(v=>v.Voucher);
        foreach(var batch in sources.GroupBy(s=>s.Voucher))
        {
            var all=legs[batch.Key].OrderBy(v=>v.LegId).ToArray();
            var valid=all.Length>0 && all.All(v=>v.Branch==branch && v.Valid && v.LegId>0 &&
                Money(v.Debit) && Money(v.Credit) && (v.Debit>0)!=(v.Credit>0)) &&
                all.Select(v=>v.LegId).Distinct().Count()==all.Length &&
                all.Sum(v=>v.Debit)==all.Sum(v=>v.Credit);
            foreach(var group in batch.GroupBy(s=>(s.Ledger,Loan:s.Product=="LOAN")))
            {
                var items=group.OrderBy(s=>s.RowId).ToArray();
                var mapped=all.Where(v=>v.Ledger==group.Key.Ledger).ToArray();
                var total=items.Sum(s=>s.Amount);
                var match=valid && batch.Key>0 && batch.Key!=floor && group.Key.Ledger>0 && group.Key.Ledger!=floor &&
                    mapped.Length>0 && mapped.All(v=>(group.Key.Loan?v.Credit:v.Debit)>0) &&
                    mapped.Sum(v=>group.Key.Loan?v.Credit:v.Debit)==total &&
                    (mapped.Length==1 || mapped.Select(v=>group.Key.Loan?v.Credit:v.Debit).Order()
                        .SequenceEqual(items.Select(s=>s.Amount).Order())) &&
                    items.All(s=>s.Branch==branch && s.Day<asOf && s.Year>0 && s.Account>0 && s.Member>0 && s.Scheme>0 &&
                        s.RowId>0 && s.Amount>0 && Money(s.Amount) && !repeated.Contains((group.Key.Loan,s.RowId)) &&
                        all.All(v=>v.Year==s.Year && v.Day==s.Day));
                // A shared FD debit may cover several accounts. RD vouchers often have one
                // debit per account. Equal amounts prove the group, not the individual linkage.
                var stamp=Stamp(new {items,all});
                decimal Value(LegacyLeg v)=>group.Key.Loan?v.Credit:v.Debit;
                var used=new HashSet<decimal>();
                foreach(var s in items)
                {
                    var raw=s.Calculated-s.Paid;
                    var key=FormattableString.Invariant($"settlement/{s.Product}/{s.Account}/{s.RowId}");
                    List<string> reasons=[];
                    latest.TryGetValue(key,out var review);
                    var choices=mapped.Where(v=>mapped.Length==1 || Value(v)==s.Amount).ToList();
                    var leg=choices.Count==1 ? choices[0] : choices.SingleOrDefault(v=>v.LegId==review?.LegId && match);
                    if(!match) reasons.Add("voucher-allocation");
                    if(leg==null || (leg.Member!=0 && leg.Member!=floor && leg.Member!=s.Member) ||
                        (leg.Loan!=0 && leg.Loan!=floor && (!group.Key.Loan || leg.Loan!=s.Account)) ||
                        review?.LegId!=null && review.LegId!=leg.LegId ||
                        mapped.Length>1 && (duplicateClaims.Contains(leg.LegId) || !used.Add(leg.LegId))) reasons.Add("ambiguous-leg");
                    if(!s.Closed || !s.Clean || s.Principal!=0 || ambiguous.Contains((s.Product,s.Account)))
                        reasons.Add("closure-history");
                    if(!Money(s.Calculated) || !Money(s.Paid) || s.Product is not ("FD" or "RD" or "LOAN") ||
                        (group.Key.Loan ? s.Paid!=0 || raw!=s.Amount : s.Paid!=s.Amount || raw!=-s.Amount))
                        reasons.Add("unsupported-entitlement");
                    if(Fields.Any(f=>f.Source.Account==s.Account && f.Source.Product==(group.Key.Loan?"LOAN":"TERM")))
                        reasons.Add("fractional-source");
                    var state=raw==0 ? "balanced" : State(key,stamp,s.Amount,reasons.Count==0,out _);
                    if(raw!=0 && state!="accepted") Issues.Add($"{key} {state}. Verify entitlement, closure and voucher allocation.");
                    Allocations.Add(new(s,leg?.LegId,total,match,key,stamp,state,review,reasons));
                }
            }
        }
    }

    public void Trace(List<LegacyMovementTrace> rows)
    {
        foreach(var g in rows.GroupBy(t=>(t.Product,t.Member,t.Account,t.Head)))
        {
            var k=g.Key;
            var (increase,decrease)=k.Product=="D"?("receipt_amount","paid_amount"):k.Head switch
            {
                "ordinary"=>("intcalc_amt","intcoll_amt"),
                "penal"=>("picalc_amt","picoll_amt"),
                _=>("disb_amt","prlcoll_amt")
            };
            var changes=Fields.Where(f=>f.Source.Product==k.Product && f.Source.Member==k.Member &&
                f.Source.Account==k.Account && (f.Source.Field==increase || f.Source.Field==decrease)).ToList();
            if(changes.Count==0) continue;
            if(changes.Any(f=>!g.Any(t=>t.RowId==f.Source.RowId && t.Day==f.Source.Day &&
                (f.Source.Field==increase?t.Increase:t.Decrease)==f.Source.Original)))
                Issues.Add($"Inconsistent precision trace for {k}.");
            if(changes.Any(f=>f.Original==null)) { Issues.Add($"Unsupported precision for {k}."); continue; }
            decimal amount=0;
            foreach(var t in g)
            {
                if(!decimal.TryParse(t.Increase,NumberStyles.Float,CultureInfo.InvariantCulture,out var plus) ||
                    !decimal.TryParse(t.Decrease,NumberStyles.Float,CultureInfo.InvariantCulture,out var minus))
                {
                    Issues.Add($"Invalid ledger amount for {k}.");
                    break;
                }
                amount+=plus-minus;
            }
            var delta=changes.Where(f=>f.State=="accepted").Sum(f=>f.Source.Field==increase?f.Difference!.Value:-f.Difference!.Value);
            Balances.Add(new(k.Product,k.Member,k.Account,k.Head,amount,delta,g.ToList()));
        }
    }

    public void Evaluate(string? evidence,List<LegacySource> sources,List<LegacyLeg> legs,
        List<LegacyField> fields,List<DemandPin> pins,int expectedPins)
    {
        try { Read(evidence); }
        catch(JsonException) { Issues.Add("Unreadable reconciliation decisions."); latest.Clear(); }
        if(Issues.Count>0) latest.Clear();
        Pins.AddRange(pins);
        if(pins.Count!=expectedPins || pins.Any(p=>!p.Valid) ||
            pins.DistinctBy(p=>(p.Demand,p.Detail,p.Field)).Count()!=pins.Count)
            Issues.Add("Missing, changed, unsettled or unexpected demand precision source.");
        if(expectedPins>0 && string.IsNullOrWhiteSpace(DemandReview)) Issues.Add("Missing legacy_precision_review.");
        var duplicates=fields.GroupBy(f=>(f.Product,f.Member,f.Account,f.RowId,f.Field))
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        foreach(var f in fields)
        {
            var key=FormattableString.Invariant($"ledger/{f.Product}/{f.Member}/{f.Account}/{f.RowId}/{f.Field}");
            var stamp=Stamp(new {branch,f});
            decimal? raw=null,candidate=null;
            if(decimal.TryParse(f.Original,NumberStyles.Float,CultureInfo.InvariantCulture,out var n) &&
                n>=0 && n<10000000000000000m && n!=decimal.Round(n,2) &&
                double.TryParse(f.Original,NumberStyles.Float,CultureInfo.InvariantCulture,out var dbl) && double.Parse(n.ToString(CultureInfo.InvariantCulture),CultureInfo.InvariantCulture)==dbl)
            {
                raw=n;
                candidate=decimal.Round(n,2,MidpointRounding.AwayFromZero);
            }
            bool eligible=raw.HasValue && Math.Abs(candidate!.Value-raw.Value)<=0.000000001m && f.Day<asOf &&
                f.RowId>0 && f.Account>0 && !string.IsNullOrWhiteSpace(f.Snapshot) &&
                !duplicates.Contains((f.Product,f.Member,f.Account,f.RowId,f.Field)) && (f.Product switch
                {
                    "LOAN"=>f.Field is "intcalc_amt" or "intcoll_amt" or "prlcoll_amt" or "disb_amt" or "picalc_amt" or "picoll_amt",
                    "D"=>f.Member>0 && (f.Field is "receipt_amount" or "paid_amount"),
                    _=>false
                });
            var state=State(key,stamp,candidate??0,eligible,out var review);
            Fields.Add(new(f,candidate,key,stamp,state,review,raw));
            if(state!="accepted") Issues.Add($"{key} {state}. Individual source review required.");
        }
        if(Fields.Any(f=>f.State=="accepted"))
            Issues.Add("Approved source adjustments require downstream opening and daily balance reconciliation.");
        Match(sources,legs);
        foreach(var key in latest.Keys.Except(seen)) Issues.Add($"Stale or missing reconciliation source {key}.");
    }
}
