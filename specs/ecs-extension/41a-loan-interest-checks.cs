#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-loan-interest-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

DateOnly start = new(2026, 11, 1), end = start.AddMonths(1);
var terms = new LoanInterestTerms(end, 1, 0, 2, 3, 10, 10);
Loan_Trn Issue(double amount) => new() { Trn_Status = "I", Trn_Date = new(2026,11,1), Disb_Amt = amount };
Loan_Trn Payment(int offset, double amount) => new()
    { Trn_Status = "R", Trn_Date = start.AddDays(offset).ToDateTime(default), PrlColl_Amt = amount };
decimal[] Run(Loan_Trn[] rows, Loan_Roi[] rates, int days = 30)
{
    List<decimal> amounts = [];
    DateOnly from = start;
    decimal product = 0, posted = 0;
    for (int i = 0; i < days; i++)
    {
        var step = Calculate(terms, Ordinary, from, from.AddDays(1), product, posted, rows, rates, _ => 0).Single();
        amounts.Add(step.Amount);
        (from, product, posted) = (step.End, step.Product, step.Target);
    }
    if (Calculate(terms, Ordinary, from, from, product, posted, rows, rates, _ => 0).Count != 0)
        throw new Exception("Repeat accrued a covered date.");
    return amounts.ToArray();
}
var month = Run([Issue(10000)], []);
Check(month.Sum() == 82 && month.Take(3).SequenceEqual([3m,2m,3m]), "T01 ₹82 across 30 independent closes");
Check(Run([Issue(365)], [], 5).SequenceEqual([0m,0m,0m,0m,1m]), "T02 four checkpoints before the midpoint");
Check(Run([Issue(36500)], [new() { Roi_Wef = new(2026,11,11), Roi = 12 }], 20).Sum() == 220, "T03 rate changes");
var paid = Run([Issue(36500), Payment(29,18250)], []);
Check(paid.Take(29).Sum() == 290 && paid.Last() == 5, "T04 same-day repayment");
Check(Run([Issue(10000), Payment(15,5000)], []).Sum() == 62, "T04 fractional products survive principal changes");
var overdue = end.AddDays(1);
EcsInterestEvent[] earnings =
[
    new() { Event_Id=1, Kind="opening", BusinessDate=start, Amount=300, Due_Date=end, Overdue_Date=overdue },
    new() { Event_Id=2, Kind="earning", BusinessDate=end, Amount=10, Due_Date=end.AddMonths(1), Overdue_Date=end.AddMonths(1).AddDays(1) }
];
EcsInterestAllocation[] settlements =
[
    new() { Event_Id=1, Kind="demand", Amount=300, Effective_Date=end },
    new() { Event_Id=1, Kind="settlement", Amount=200, Allocation_Id=3, Effective_Date=overdue },
    new() { Event_Id=1, Kind="reversal", Reverses=3, Effective_Date=overdue.AddDays(1) }
];
LoanInterestBalance At(DateOnly date) => Balance(Periods(earnings,settlements,date), date);
Check(At(start)==new LoanInterestBalance(300,0,0) && At(end)==new LoanInterestBalance(10,300,0)
    && At(overdue)==new LoanInterestBalance(10,100,100) && At(overdue.AddDays(1)).Overdue==300,
    "B release, settlement and reversal keep overdue within unpaid due");
var dem = new Loan_Trn { Trn_Date=end.ToDateTime(default), Due_Date=end.ToDateTime(default), Prl_Dem=1000 };
for (int pi=0; pi<=3; pi++)
{
    var periods = Calculate(terms with { PenalApplication=pi, GraceDays=1 }, Penal, end, end.AddDays(3),
        0, 0, [dem], [], d=>At(d).Overdue);
    Check(pi<=1 ? periods.Count==0 : periods.First().PrincipalBase==0 &&
        periods.Last().PrincipalBase==(pi==2 ? 1000 : 1300), $"T06 application {pi}, grace and overdue interest");
}
Check(Calculate(terms with { StopExclusive=start.AddDays(3) }, Ordinary,start,end,0,0,[Issue(36500)],[],_=>0)
    .Single().Amount==30,"T07 exclusive stop");
Check(ExclusiveEnd(new(2027,3,30),true)==new DateOnly(2027,4,1) &&
      ExclusiveEnd(new(2027,3,30),false)==new DateOnly(2027,3,31),"T18 March holiday coverage");
// Exercise the same event planner used by Day End. No cutover rows or DB writes.
var sample = new DailyLoanAccount(
    new Loan_Master { Loan_Id=71, Mem_Id=91, BrCode="1429", FirstInt_DueDate=end.ToDateTime(default), Roi=10 },
    new Loan_Schemes { Int_Frequency=1, Int_Application=2, PI_Application=3 }, false, null);
var streams = new[]{Ordinary,Penal}.Select((head,i)=>new EcsInterestCoverage
{
    BrCode="1429", Account_Id=71, Member_Id=91, Head=head, Stream_Id=i+1, Anchor_Date=start,
    First_Uncovered=start, Opening_Date=start, Inputs="{}"
}).ToDictionary(c=>c.Head);
var receipt=Payment(29,18250);
receipt.Trn_Id=19;
receipt.IntCalc_Date=receipt.Trn_Date;
receipt.IntCalc_Amt=290;
receipt.IntColl_Amt=290;
var fixtureRows = new List<Loan_Trn> { Issue(36500),receipt };
List<EcsInterestEvent> fixtureEvents = [];
List<EcsInterestAllocation> fixtureAllocations = [];
EcsDailyLoanInterestHandler.LoanPlan Preview(DateOnly asOf)
{
    var fixture=new DailyLoanBook([sample],fixtureRows.ToLookup(_=>71m),Array.Empty<Loan_Roi>().ToLookup(_=>71m),
        streams.Values.ToLookup(c=>c.Account_Id),fixtureEvents.Where(e=>e.Kind!="checkpoint").ToLookup(e=>e.Stream_Id),
        fixtureAllocations.ToLookup(a=>a.Stream_Id));
    return EcsDailyLoanInterestHandler.Plan(sample,fixture,streams,asOf,asOf.AddDays(1),
        new DtoDayProcess { BrCode="1429", Created_By=5, YrId=2026, ProcessDate=asOf.ToDateTime(default) },start);
}
var result = Preview(end.AddDays(-1));
Check(result.Events.Single(e=>e.Source=="receipt").Ledger_Id==19 && result.Settlements.Single().Allocation.Amount==290,
    "Reuse receipt coverage and settle it once");
var earned=result.Events.Single(e=>e.Source=="day_end" && e.Kind=="earning");
var ledger=EcsDailyLoanInterestHandler.CreateLedgerRow(earned,71,14290000001,3);
Check(ledger.IntCalc_Amt==5 && ledger.PICalc_Date==null && ledger.IntCalc_Date==end.ToDateTime(default)
    && ledger.Voc_Id==14290000000 && ledger.Demand_Id==ledger.Voc_Id && ledger.IntColl_Amt==0 && ledger.PrlColl_Amt==0
    && ledger.Disb_Amt==0 && ledger.PIColl_Amt==0 && ledger.Trn_Status=="A", "Loan ledger posts only ₹5 without money or voucher");
fixtureRows.Add(ledger);
foreach(var e in result.Events)
{
    e.Event_Id=fixtureEvents.Count+1;
    fixtureEvents.Add(e);
    var c=streams[e.Head];
    c.Inputs=e.Inputs;
    c.First_Uncovered=e.Period_End;
    c.Posted_Target=e.Posted_Target;
    c.Exact_Accumulated=e.Exact_Target;
    if (PriorProduct(c)/36500m!=e.Exact_Target) throw new Exception("Stored product lost precision.");
}
Check(result.Events.Count(e=>e.Kind=="checkpoint")==30,"Independent penal coverage and exact target restoration");
foreach(var (e,a) in result.Settlements)
{
    a.Event_Id=e.Event_Id;
    fixtureAllocations.Add(a);
}
var replay=Preview(end.AddDays(-1));
Check(replay.Events.Count==0 && replay.Settlements.Count==0,"Repeated close earns and allocates nothing");
Check(Preview(end).Events.Single(e=>e.Head==Ordinary).Amount==5,"Next day resumes coverage after settlement");
var stopTerms=EcsDailyLoanInterestHandler.Terms(sample, new EcsInterestCoverage
    {Inputs="""{"graceDays":3,"stopExclusive":"2026-11-20"}"""});
Check(stopTerms.GraceDays==3 && stopTerms.StopExclusive==new DateOnly(2026,11,20),"Reconciled stop and grace");
var rd=EcsDailyLoanInterestHandler.Terms(new DailyLoanAccount(
    new Loan_Master{Loan_Type=4,Last_DueDate=end.ToDateTime(default),Roi=10},sample.Scheme,false,null));
Check(rd.StopExclusive==end && rd.PenalApplication==0 && rd.InterestApplication==2,"Pledged RD maturity rule");

if (!args.Contains("--ecs-test")) return;

var cs = new NpgsqlConnectionStringBuilder
{
    Host="localhost", Database="ecs_test", Username=Environment.GetEnvironmentVariable("PGUSER"),
    Port=int.Parse(Environment.GetEnvironmentVariable("PGPORT") ?? "5432"),
    Password=Environment.GetEnvironmentVariable("PGPASSWORD"), Pooling=false,
    Options="-c default_transaction_read_only=on", CommandTimeout=120
};
await using var db = new CSISContext(new DbContextOptionsBuilder<CSISContext>().UseNpgsql(cs.ConnectionString).Options);
await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
Check(await db.Database.SqlQueryRaw<bool>("select current_database()='ecs_test' and current_setting('transaction_read_only')='on' as \"Value\"").SingleAsync(),
    "ecs_test read-only connection");
var work = new UnitOfWork(db);
var close = new EcsDailyLoanInterestHandler(work);
foreach (string branch in new[]{"11005","1429"})
{
    var day = await db.Business_Day.Where(b => b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="E")
        .MaxAsync(b=>b.Calendar_Date);
    var date = DateOnly.FromDateTime(day);
    var book = await work.DailyLoanInterest.ReadAsync(branch,date);
    Check(book.Accounts.Count>0 && book.Accounts.All(a=>a.Loan.BrCode==branch && a.Scheme?.BrCode==branch),
        $"{branch} scoped loan inventory");
    Check(!await db.Ecs41Cutover.AnyAsync(x=>x.BrCode==branch && x.Enabled)
        && await close.PositionAsync(branch,book.Accounts.First().Loan.Loan_Id,date)==null
        && await close.CloseAsync(new DtoDayProcess { BrCode=branch, ProcessDate=day }) == new DailyLoanTotals(0,0,0)
        && !db.ChangeTracker.HasChanges(), $"{branch} disabled path staged no writes");

    // Compare a single day at a synthetic zero rounding anchor with the legacy
    // formula. These are not opening balances and must never be posted.
    int checkedLoans=0, outside=0, stopped=0, differences=0, penalties=0, positiveBase=0;
    foreach(var account in book.Accounts)
    {
        var loan=account.Loan;
        var rows=book.Rows[loan.Loan_Id].ToList();
        if(!rows.Any(t=>t.Disb_Amt>0)) continue;
        var contract=EcsDailyLoanInterestHandler.Terms(account);
        if(contract.StopExclusive<=date) {stopped++;continue;}
        var rates=book.Rates[loan.Loan_Id].ToList();
        var fresh=Calculate(contract,Ordinary,date,date.AddDays(1),0,0,rows,rates,_=>0).Single();
        var legacy=EcsInterestCalculator.Calculate(EcsAccrualHead.Interest, contract.InterestApplication,
            rows.Select(t=>new EcsTrnDelta(t.Trn_Date,t.Disb_Amt,t.Prl_Dem,t.PrlColl_Amt,t.IntCalc_Amt,t.IntColl_Amt)).ToArray(),
            rates.Select(r=>new EcsRateEvent(r.Roi_Wef,r.Roi,r.Pi)).ToArray(),loan.Roi,loan.Pi,day,day.AddDays(1));
        if ((decimal)legacy.Amount!=fresh.Amount) differences++;
        if (contract.PenalApplication==2)
        {
            // Independent daily check: filter eligible demands before summing principal.
            var aged=rows.Where(t=>(t.Due_Date??t.Trn_Date).Date.AddDays(contract.GraceDays)<day)
                .Sum(t=>(decimal)t.Prl_Dem);
            var basis=Math.Max(0,aged-rows.Sum(t=>(decimal)t.PrlColl_Amt));
            var pct=(decimal)(rates.LastOrDefault()?.Pi??loan.Pi);
            var expected=decimal.Round(basis*pct/36500m,0,MidpointRounding.AwayFromZero);
            var penalty=Calculate(contract,Penal,date,date.AddDays(1),0,0,rows,rates,_=>0).Single();
            if(penalty.PrincipalBase!=basis || penalty.Amount!=expected)
                throw new Exception($"Penal disagreement for branch {branch}, loan {loan.Loan_Id}");
            penalties++;
            if(basis>0) positiveBase++;
        }
        checkedLoans++;
        if(loan.Loan_Type!=1) outside++;
    }
    Console.WriteLine($"{branch} as of {date:yyyy-MM-dd}: {checkedLoans} checked, {outside} outside salary, {stopped} stopped, {differences} differences");
    Check(checkedLoans>0 && differences==0, "Ordinary one-day comparison");
    Check(penalties>0,$"{branch} penal comparison: {penalties} checked, {positiveBase} positive overdue bases");
}
await tx.RollbackAsync();
