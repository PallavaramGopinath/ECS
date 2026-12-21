using System.Text.Json;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

// Classification evidence lives in the existing branch record. No default approvals.
public sealed record ProductRule(string Branch,string Product,decimal Scheme,string Head,string Direction,
    string Treatment,DateOnly From,DateOnly Through,string SourceRule,string Evidence,decimal Reviewer,
    decimal? Member=null,decimal? Account=null,string? Reason=null);

public sealed class EcsProductRules
{
    private readonly List<ProductRule> rules;
    public static EcsProductRules Empty { get; }=new([]);
    private EcsProductRules(List<ProductRule> rows) => rules=rows;
    public bool HasRules=>rules.Count>0;

    public static EcsProductRules Read(string branch,string? evidence)
    {
        if(evidence==null) return Empty;
        using var doc=JsonDocument.Parse(evidence);
        if(doc.RootElement.ValueKind!=JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("product_rules",out var data)) return Empty;
        var rows=data.Deserialize<List<ProductRule>>() ?? throw new InvalidOperationException("Invalid product rules.");
        foreach(var r in rows)
        {
            if(r==null || r.Branch!=branch || r.Scheme<=0 || r.From==default || r.Through<r.From ||
                r.Reviewer<=0 || string.IsNullOrWhiteSpace(r.SourceRule) || string.IsNullOrWhiteSpace(r.Evidence) ||
                r.Head is not ("ordinary" or "penal") || r.Product is not ("LOAN" or "D" or "MEM" or "FD" or "CC" or "RD") ||
                r.Direction!=(r.Product=="LOAN" || r.Head=="penal" ? "receivable" : "payable") ||
                r.Treatment is not ("accruing" or "non-interest" or "collection-only" or "historically-settled" or "separate-product") ||
                r.Treatment=="collection-only" && (r.Product!="LOAN" || r.Head!="penal" || !r.Account.HasValue) ||
                r.Member.HasValue!=r.Account.HasValue ||
                r.Account.HasValue && (r.Member<=0 || r.Account<=0 || string.IsNullOrWhiteSpace(r.Reason)))
                throw new InvalidOperationException("Invalid product classification scope, direction or evidence.");
        }
        return new(rows);
    }

    public ProductRule? Resolve(string branch,string product,decimal scheme,decimal member,decimal account,
        string head,DateOnly day,DateOnly through)
    {
        var matching=rules.Where(r=>r.Branch==branch && r.Product==product && r.Scheme==scheme && r.Head==head &&
            (r.Account==null || r.Member==member && r.Account==account)).ToList();
        if(matching.All(r=>r.From>through)) return null;
        var current=matching.Where(r=>r.From<=through && r.Through>=day).ToList();
        if(current.Count!=1 || current[0].From>day || current[0].Through<through)
            throw new InvalidOperationException($"Review expired, changing or conflicting classifications for {product}/{account}/{head}.");
        return current[0];
    }

    public static bool Exempt(ProductRule? rule,bool anyRate,bool anyActivity,bool registered)
    {
        if(rule==null || rule.Treatment=="accruing") return false;
        if(rule.Treatment!="non-interest")
            throw new InvalidOperationException($"Review {rule.Treatment} before excluding a live interest head.");
        if(anyRate || anyActivity || registered)
            throw new InvalidOperationException("Non-interest approval conflicts with rates, financial activity or coverage.");
        return true;
    }

    public bool MemberExempt(string branch,decimal member,int scheme,DateOnly day,DateOnly through,
        IEnumerable<Deposit_Trn> rows,IEnumerable<Deposit_Roi_Templates> rates,bool registered)
    {
        var rule=Resolve(branch,"D",scheme,member,scheme,"ordinary",day,through);
        return Exempt(rule,rates.Any(r=>r.Interest_Rate!=0),
            rows.Any(t=>t.Interest_Calculated_Amount!=0 || t.Interest_Paid_Amount!=0),registered);
    }
}

public sealed partial class EcsDepositInterestRepository
{
    public async Task<EcsProductRules> ActiveRulesAsync(string branch,DateOnly day)
    {
        var evidence=await db.Ecs41Cutover.Where(c=>c.BrCode==branch && c.Enabled && c.Cutover_Date<=day)
            .Select(c=>c.Evidence).SingleOrDefaultAsync();
        return EcsProductRules.Read(branch,evidence);
    }
}
