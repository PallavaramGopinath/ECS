using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public sealed record HeadAssessment(CutoverHead Key,decimal Scheme,string Direction,
    string Treatment,decimal Balance,bool RequiresStream,List<string> Reasons);

public sealed class ReadinessInventory
{
    private readonly Dictionary<CutoverHead,HeadAssessment> heads=[];
    public List<HeadAssessment> Cases=>heads.Values.OrderBy(x=>x.Key.Product,StringComparer.Ordinal)
        .ThenBy(x=>x.Key.Member).ThenBy(x=>x.Key.Account).ThenBy(x=>x.Key.Head,StringComparer.Ordinal).ToList();

    public void Add(CutoverHead key,decimal scheme,decimal balance,string treatment,bool requiresStream,
        params string[] reasons)
    {
        if(!heads.TryGetValue(key,out var item))
        {
            item=new(key,scheme,key.Product=="LOAN" || key.Head=="penal"?"receivable":"payable",
                treatment,balance,requiresStream,[]);
            heads.Add(key,item);
        }
        else if(item.Balance!=balance || item.Scheme!=scheme || item.RequiresStream!=requiresStream)
            throw new InvalidOperationException($"Conflicting inventory for {key}.");
        foreach(var reason in reasons)
            if(!item.Reasons.Contains(reason)) item.Reasons.Add(reason);
    }

    public static bool SameKeys(IEnumerable<CutoverHead> expected,IEnumerable<CutoverHead> actual)
    {
        var a=expected.ToList();
        var b=actual.ToList();
        return a.Count==b.Count && a.Distinct().Count()==a.Count && a.ToHashSet().SetEquals(b);
    }

    public static List<string> Collisions(NextPeriodReview review)
    {
        List<string> errors=[];
        if(review.Masters.Count+review.VerifiedZeroDates.Count>1)
            errors.Add("Duplicate demand controls for target month.");
        foreach(var m in review.Masters)
        {
            if(m.Status!="preliminary")
                errors.Add($"Demand {m.Id} due {m.Due:yyyy-MM-dd} is {m.Status}. Saved offices {m.SavedOffices.Count}, pending {m.PendingOffices.Count}.");
            if(m.MissingVouchers.Count>0 || m.Vouchers.Any(v=>v.Payments!=v.Receipts))
                errors.Add($"Demand {m.Id} has missing or unbalanced recovery vouchers.");
        }
        foreach(var due in review.VerifiedZeroDates)
            errors.Add($"Demand period {due:yyyy-MM-dd} already has a verified zero outcome.");
        return errors;
    }
}
