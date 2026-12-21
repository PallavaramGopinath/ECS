#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-salary-list-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

static void Reject(Action action,string label)
{
    try { action(); }
    catch(InvalidOperationException) { Check(true,label);return; }
    throw new Exception(label);
}

var stamp=new DateTime(2026,11,24,9,15,0);
var m=new Mem_Demand_Master {BrCode="1429",Demand_Id=101,DemandCalculationDate=stamp.Date,
    DemandDate=new(2026,12,5),Ecs41_Origin="preliminary",Ecs41_Version=1,Usr_Id=9};
var people=new Dictionary<decimal,EcsDemandMemberRow>{
    [1]=new(){MemId=1,MemberName="A & <Test>",MemberNo="0001",PerNo="=7+2",OfficeId=11,MemberStatus=1},
    [2]=new(){MemId=2,MemberName="Stopped person",MemberNo="002",OfficeId=11,MemberStatus=1},
    [3]=new(){MemId=3,MemberName="Other office",MemberNo="003",OfficeId=12,MemberStatus=1}
};
Mem_Demand Line(int id,int member,string type,double total)=>new(){BrCode="1429",Demand_Id=101,
    Ecs41_Version=1,Id=id,Mem_Id=member,Demand_Type=type,Total_Demand=total,Is_Active=true};
var loan=Line(1,1,"L",440);
loan.Loan_Id=10; loan.Loan_Prl_Current=100; loan.Loan_Int_Current=340;
var debtor=Line(2,1,"S",500.37);
debtor.Debtor_Led_Id=5; debtor.Debtor_Total=debtor.Debtor_Current=500.37; debtor.Ecs41_Debtor_Total=500.37m;
var stop=Line(3,2,"D",100);
stop.Stop_Demand=true; stop.Deposit_Current=100;
var rd=Line(4,3,"R",200); rd.RD_Demand=200;
var estimates=new Dictionary<decimal,decimal>{{10,40}};
Ecs41OfficeSnapshot Copy(int office,params Mem_Demand[] lines)=>EcsSalaryList.Create(m,office,"Office "+office,
    "Example society",stamp,lines.ToList(),people,estimates);
var first=Copy(11,loan,debtor,stop);
var second=Copy(12,rd);
string Html(Ecs41OfficeSnapshot s)=>Encoding.UTF8.GetString(EcsSalaryList.Read(s.Rendered_Copy,false));
var html=Html(first);
var excel=EcsSalaryList.Read(first.Rendered_Copy,true);
Check(first.Total==940.37m && first.Excluded==100 && second.Total==200,"deductions, exact paise and exclusions reconcile by office");
Check(html.Contains("Preliminary salary demand") && html.Contains("Calculation 101") && html.Contains("05-12-2026")
    && html.Contains("24-11-2026") && html.Contains("Office 11") && html.Contains("1429"),"label, branch, office and dates");
Check(html.Contains("0001") && html.Contains("&lt;Test&gt;") && !html.Contains("Stopped person") &&
    !html.Contains("Other office") && !Html(second).Contains("0001"),"escaped member identity, stopped and other office excluded");
Check(html.Contains("340.00") && html.Contains("40.00") && html.Contains("940.37"),"projection shown and counted once");
using(var doc=JsonDocument.Parse(first.Display_Data))
{
    var root=doc.RootElement;
    Check(root.GetProperty("members").GetArrayLength()==1 && root.GetProperty("exclusions").GetArrayLength()==1
        && root.GetProperty("components").GetArrayLength()==3,"audit snapshot preserves identities and component facts");
}
using(var zip=new ZipArchive(new MemoryStream(excel)))
{
    using var workbook=zip.GetEntry("xl/workbook.xml")!.Open();
    Check(XDocument.Load(workbook).ToString().Contains("$1:$6"),"Excel repeats list identity and column headings");
    using var stream=zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
    var sheet=XDocument.Load(stream);
    XNamespace ns=sheet.Root!.Name.Namespace;
    Check(!sheet.Descendants(ns+"f").Any() && sheet.Descendants(ns+"t").Any(t=>t.Value=="=7+2") &&
        sheet.Descendants(ns+"t").Any(t=>t.Value=="0001"),"Excel preserves literal employee and member numbers");
    Check(sheet.Descendants(ns+"v").Any(c=>(decimal)c==940.37m) && !sheet.ToString().Contains("Stopped person"),"Excel totals and exclusions");
}
Check(Copy(11,stop).Total==0 && !Html(Copy(11,stop)).Contains("Stopped person"),"all stopped office has a zero list");
Reject(()=>Copy(11,rd),"cross-office mixing blocked");
Reject(()=>Copy(11,debtor,debtor),"duplicate sundry rejected");
m.IsDemandUpdated=true;
Reject(()=>Copy(11,loan),"posted calculation cannot issue a preliminary list");
m.IsDemandUpdated=false;
m.DemandMaster_Delete=true;
Reject(()=>Copy(11,loan),"deleted calculation cannot generate a new list");
m.DemandMaster_Delete=false;
m.Demand_Id=102; m.Ecs41_Version=2;
loan.Demand_Id=102; loan.Ecs41_Version=2;
people[1].MemberName="Changed"; people[1].OfficeId=12;
var revised=Copy(12,loan);
Check(Html(revised).Contains("Changed") && Html(revised).Contains("Calculation 102") && revised.Total==440,
    "reissued calculation has independent version");
Check(Html(first)==html && excel.SequenceEqual(EcsSalaryList.Read(first.Rendered_Copy,true)),
    "both original files byte-stable after replacement and office change");
var firstDay=new DateOnly(2026,11,1);
var steps=EcsDailyLoanInterest.Calculate(new(new(2026,12,5),1,0,2,0,10,0),"ordinary",firstDay,
    new(2026,12,5),0,0,[new(){Trn_Date=firstDay.ToDateTime(default),Disb_Amt=36500,Trn_Status="I"}],
    [],_=>0,new(2026,12,1));
Check(steps.Sum(x=>x.Amount)==340 && steps.Last().Amount==40,"loan projection splits at month boundary without changing total");
if (args.Contains("--sample"))
{
    File.WriteAllText("/private/tmp/ecs41-synthetic-list.html",html);
    File.WriteAllBytes("/private/tmp/ecs41-synthetic-list.xlsx",excel);
    var many=Enumerable.Range(100,150).Select(i=>
    {
        people[i]=new(){MemId=i,MemberNo=i.ToString("00000"),MemberName=$"Sample member {i}",OfficeId=12,MemberStatus=1};
        var row=Line(i,i,"D",100);
        row.Demand_Id=102; row.Ecs41_Version=2; row.Deposit_Current=100;
        return row;
    }).ToArray();
    var large=Copy(12,many);
    Check(large.Total==15000,"multi-page office total");
    File.WriteAllText("/private/tmp/ecs41-synthetic-many.html",Html(large));
}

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
foreach(var branch in new[]{"11005","1429"})
{
    var asOf=await db.Business_Day.Where(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="E").MaxAsync(b=>b.Calendar_Date);
    var target=new DateTime(asOf.Year,asOf.Month,1).AddMonths(1);
    Check(!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),$"{branch} disabled");
    var live=await work.EcsDemand.GetLiveMastersAsync(branch,int.MaxValue);
    var existing=live.Single(m=>m.DemandDate==target);
    Check(existing.IsDemandUpdated && !existing.IsRecoveryUpdated,$"{branch} legacy posted target {target:yyyy-MM-dd} pending recovery");
    var handler=new EcsDemandHandler(work);
    var denied=await handler.ConfirmDispatchAsync(new(101,11,1,"  "),new(){BrCode=branch,UsrId=9});
    Check(!denied.Success,$"{branch} dispatch requires evidence before starting a write");
    var lists=await handler.SalaryListsAsync(branch);
    Check(lists.Count==0 && !await db.Ecs41Dispatch.AnyAsync(d=>d.BrCode==branch),$"{branch} no 41a snapshots or dispatch records");
    Check(await handler.SalaryCopyAsync(branch,existing.Demand_Id,11,1,false)==null &&
        !await work.FinalDemand.CanDispatchAsync(branch,existing.Demand_Id,11,1),$"{branch} legacy calculation cannot supply a snapshot");
    var history=await handler.GetReportHistoryAsync(new(){BrCode=branch,YrId=existing.Yr_Id,CurrentDate=asOf});
    Check(history.Any(x=>x.DemandId==existing.Demand_Id && x.Origin==null),$"{branch} legacy report selection preserved");
    var summary=await handler.GetSavedSummaryAsync(existing.Demand_Id,branch);
    Check(summary!=null && summary.Offices.Count>0 && summary.Members.Count>0,$"{branch} live summary {summary?.Offices.Count} offices");
    Check(!db.ChangeTracker.HasChanges(),$"{branch} report reads stage no changes");
}
await tx.RollbackAsync();
