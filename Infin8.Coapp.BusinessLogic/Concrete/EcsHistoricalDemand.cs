using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public sealed record HistoricalDemandControl(decimal DemandId,long? Version,decimal Gross,decimal Excluded,
    decimal Restricted,decimal Revised,decimal Advances,decimal Excess,decimal Collected,int StoppedZero,
    List<RecoveryControl> Vouchers,List<string> Issues)
{
    public List<decimal> LegacyDepositSubtotals { get; init; }=[];
    public List<decimal> UncollectedAdvances { get; init; }=[];
    public int AdvanceRows { get; init; }
    public int ExcessRows { get; init; }
    public decimal Salary=>Gross-Excluded;
}

// Only for comparing saved historical records. The writer always uses Totals on the issued lines.
public partial class EcsDemandHandler
{
    public static HistoricalDemandControl CompareHistorical(string branch,Mem_Demand_Master master,
        IReadOnlyList<Mem_Demand> lines,List<RecoveryControl> vouchers)
    {
        decimal gross=0,excluded=0,restricted=0,revised=0,advance=0,excess=0,collected=0;
        int stoppedZero=0, advances=0, excesses=0;
        List<decimal> subtotals=[],uncollected=[];
        List<string> issues=[];
        Dictionary<decimal,decimal> receipts=[];
        var zero=BranchScopedId.Floor(branch);
        var ids=new HashSet<decimal>();
        if(master.BrCode!=branch || master.DemandMaster_Delete || master.Voc_Status!="V" || !master.IsDemandUpdated)
            throw new InvalidOperationException("Expected a verified posted demand for this branch.");
        if(lines.Count==0) issues.Add("Missing demand details.");
        foreach(var l in lines)
        {
            try
            {
                if(l.BrCode!=branch || l.Demand_Id!=master.Demand_Id || !l.Is_Active || !ids.Add(l.Id))
                    throw new InvalidOperationException("Unexpected or duplicate active detail.");
                var total=Money(l.Total_Demand);
                var paid=Money(l.Total_Collection);
                var limit=Money(l.Restricted_Demand);
                var revisedLine=Money(l.Total_Demand2);
                var components=new[]{l.Loan_Prl_Current,l.Loan_Prl_Arrear,l.Loan_Int_Current,l.Loan_Int_Arrear,
                    l.Loan_PI_Current,l.Loan_PI_Arrear,l.Deposit_Current,l.Deposit_Arrear,l.Deposit_PI_Current,
                    l.Deposit_PI_Arrear,l.RD_Demand,l.RD_PI_Calc,l.RD_PI_Arrear,l.Debtor_Current,l.Debtor_Arrear,
                    l.DueBy_Current,l.DueBy_Arrear}.Sum(Money);
                var totals=new[]{l.Loan_Total,l.Deposit_Total,l.RD_Total,l.Debtor_Total,l.DueBy_Total}.Sum(Money);
                if(components!=total) throw new InvalidOperationException("Original demand components disagree.");
                if(totals!=total)
                {
                    // Some legacy D subtotals repeat PI. Retain the IDs and verify the issued amount independently.
                    if(master.Ecs41_Origin!=null || l.Demand_Type!="D" || total<=0 ||
                        totals!=Money(l.Deposit_Total) || totals!=total+Money(l.Deposit_PI_Current)+Money(l.Deposit_PI_Arrear))
                        throw new InvalidOperationException("Original demand subtotals disagree.");
                    subtotals.Add(l.Id);
                }
                var loan=new[]{l.Loan_Prl_Current_Collection,l.Loan_Prl_Arrear_Collection,l.Loan_Int_Current_Collection,
                    l.Loan_Int_Arrear_Collection,l.Loan_PI_Current_Collection,l.loan_PI_Arrear_Collection}.Sum(Money);
                var deposit=new[]{l.Deposit_Current_Collection,l.Deposit_Arrear_Collection,
                    l.Deposit_Current_PI_Collection,l.Deposit_Arrear_PI_Collection}.Sum(Money);
                var rd=Money(l.RD_Receipt)+Money(l.RD_PI_Receipt);
                var debtor=Money(l.Debtor_Current_Collection)+Money(l.Debtor_Arrear_Collection);
                var dueBy=Money(l.DueBy_Arrear_Collection)+Money(l.DueBy_Current_Collection);
                var creditor=Money(l.Creditor_Collection);
                if(loan!=Money(l.Loan_Total_Collection) || deposit!=Money(l.Deposit_Total_Collection) ||
                    rd!=Money(l.RD_Total_Receipt) || debtor!=Money(l.Debtor_Total_Collection) ||
                    dueBy!=Money(l.DueBy_Total_Collection) || loan+deposit+rd+debtor+dueBy+creditor!=paid)
                    throw new InvalidOperationException("Recovery components disagree.");
                if(l.Demand_Type is "A" or "B")
                {
                    if(total!=0 || limit!=0 || revisedLine!=0 || paid<0 || l.Stop_Demand ||
                        (paid==0 && (l.Demand_Type!="A" || master.Ecs41_Origin!=null ||
                            !vouchers.Any(v=>v.Id==l.Voc_Id && v.Receipts>0))) ||
                        (l.Demand_Type=="A" ? l.Loan_Id<=0 || l.Loan_Id==zero || paid!=Money(l.Loan_Prl_Current_Collection)
                                           : l.Creditor_Led_Id<=0 || l.Creditor_Led_Id==zero || paid!=creditor))
                        throw new InvalidOperationException("Invalid recovery-only line.");
                    if(l.Demand_Type=="A")
                    {
                        advances++;
                        advance+=paid;
                        if(paid==0) uncollected.Add(l.Id);
                    }
                    else { excesses++; excess+=paid; }
                }
                else if(l.Demand_Type is "L" or "D" or "R" or "S")
                {
                    if(total==0)
                    {
                        if(master.Ecs41_Origin!=null || !l.Stop_Demand || paid!=0 || limit!=0 || revisedLine!=0)
                            throw new InvalidOperationException("Unexpected zero demand.");
                        stoppedZero++;
                    }
                    else
                    {
                        var original=Totals([l]);
                        gross+=original.Gross;
                        excluded+=original.Excluded;
                    }
                }
                else throw new InvalidOperationException($"Unknown demand type {l.Demand_Type}.");
                restricted+=limit;
                revised+=revisedLine;
                collected+=paid;
                if(paid>0)
                {
                    if(l.Voc_Id<=0 || l.Voc_Id==zero) throw new InvalidOperationException("Missing recovery voucher.");
                    receipts[l.Voc_Id]=receipts.GetValueOrDefault(l.Voc_Id)+paid;
                }
            }
            catch(InvalidOperationException ex) { issues.Add($"Demand {master.Demand_Id} detail {l.Id}. {ex.Message}"); }
        }
        foreach(var group in vouchers.GroupBy(x=>x.Id))
        {
            var v=group.First();
            if(group.Count()!=1 || !receipts.Remove(v.Id,out var amount) || amount!=v.Receipts || v.Payments!=v.Receipts)
                issues.Add($"Voucher {v.Id} disagrees with verified recovery.");
        }
        foreach(var id in receipts.Keys) issues.Add($"Missing verified voucher {id}.");
        if(!master.IsRecoveryUpdated) issues.Add($"Demand {master.Demand_Id} recovery incomplete.");
        return new(master.Demand_Id,master.Ecs41_Version,gross,excluded,restricted,revised,advance,excess,collected,
            stoppedZero,vouchers,issues) { LegacyDepositSubtotals=subtotals, UncollectedAdvances=uncollected,
                AdvanceRows=advances, ExcessRows=excesses };
    }
}
