#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/month-end-demand-checks.cs -- --ecs-test
// Local test database only. Application transaction boundaries are nested savepoints.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

if (!args.SequenceEqual(new[]{"--ecs-test"})) throw new Exception("Requires --ecs-test");
var cs = new NpgsqlConnectionStringBuilder {
    Host="localhost", Database="ecs_test", Pooling=false, CommandTimeout=120,
    Username=Environment.GetEnvironmentVariable("PGUSER"), Password=Environment.GetEnvironmentVariable("PGPASSWORD"),
    Port=int.Parse(Environment.GetEnvironmentVariable("PGPORT") ?? "5432")
};
await using var db=new CSISContext(new DbContextOptionsBuilder<CSISContext>().UseNpgsql(cs.ConnectionString).Options);
void Check(bool valid,string message)
{
    if (!valid) throw new Exception(message);
    Console.WriteLine("PASS "+message);
}
foreach (var branch in new[]{"11005","1429"})
{
    await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
    try
    {
        Check(await db.Database.SqlQueryRaw<bool>("select current_database()='ecs_test' as \"Value\"").SingleAsync()
            && !await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled)
            && !await db.Business_Day.AnyAsync(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="B"),
            branch+" ecs_test, no active day or daily interest");
        var fixture=new TestWork(db,tx);
        IUnitOfWork work=fixture;
        var demand=new EcsDemandHandler(work);
        var last=(await work.EcsDemand.GetLiveMastersAsync(branch,1)).Single();
        var due=last.NextDemandDate!.Value.Date;
        var month=new DateTime(due.Year,due.Month,1);
        var days=await db.Business_Day.Where(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status!="H"
            && b.Calendar_Date<month && b.Calendar_Date>=month.AddMonths(-1)).OrderByDescending(b=>b.Calendar_Date).Take(2).ToListAsync();
        var day=days.First();
        var date=day.Calendar_Date;
        var user=last.Usr_Id;
        var year=day.Yr_Id;
        var ctx=new EcsUserContextVM{BrCode=branch,CurrentDate=date,UsrId=user,YrId=year,Roles=["Admin"]};
        Check(!(await demand.PostAsync(last.Demand_Id,ctx)).Success && !(await demand.DeletePostedAsync(last.Demand_Id,ctx)).Success
            && !(await demand.DeleteExpiredDemandRowAsync(0,ctx)).Success && !(await demand.RevokeExpiredDeletionAsync(0,ctx)).Success,
            branch+" manual posting and reversal refused");
        Check(await demand.CalculateForDayEndAsync(days[1].Calendar_Date,user,year,branch)==null,branch+" ordinary day skipped");
        var priorDay=await db.Business_Day.Where(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status!="H"
            && b.Calendar_Date<month.AddMonths(-1)).OrderByDescending(b=>b.Calendar_Date).FirstAsync();
        priorDay.Calendar_Status="B";
        await db.SaveChangesAsync();
        Check((await demand.CalculateForDayEndAsync(priorDay.Calendar_Date,user,priorDay.Yr_Id,branch))!.Contains("already posted"),
            branch+" existing posted target preserved");
        priorDay.Calendar_Status="E";
        day.Calendar_Status="B";
        await db.SaveChangesAsync();
        var interest=new EcsDepositInterestHandler(work);
        var calendar=new CalendarHandler(interest,new EcsDailyLoanInterestHandler(work),work,null!,null!,
            new StagingMasterHandler(work),new StagingDetailsHandler(interest,work,null!),new StagingHistoryHandler(work),
            new StagingBalanceHandler(work,new AccountsHandler(work)),demand);
        var process=new DtoDayProcess{BrCode=branch,ProcessDate=date,YrId=year,Created_By=user};
        Check(!await calendar.DayEndProcess(process) && process.Message?.Contains("salary recovery")==true,
            branch+" pending recovery blocks Day End: "+process.Message);
        db.ChangeTracker.Clear();
        Check(await work.EcsDemand.GetOpenBusinessDayAsync(branch)==date,branch+" failed close leaves day open");
        // Simulate a completed prior recovery only within this rollback fixture.
        var previous=(await work.EcsDemand.GetMasterForUpdateAsync(last.Demand_Id,branch))!;
        previous.IsRecoveryUpdated=true;
        foreach(var office in await work.EcsDemand.GetStatusRowsForUpdateAsync(last.Demand_Id,branch)) office.Is_Recovery_Saved=true;
        await db.SaveChangesAsync();
        var vouchers=await db.Fin_Voucher.CountAsync();
        var events=await db.EcsInterestEvent.CountAsync();
        await tx.CreateSavepointAsync("fixture");
        foreach (var preliminary in new[]{false,true})
        {
            db.ChangeTracker.Clear();
            var savedId=0m;
            List<Mem_Demand> sundry=[];
            if (preliminary)
            {
                // Both current branches have no positive debtors. Seed a test payment
                // and offset it after saving to prove the saved request survives.
                var member=(await work.EcsDemand.GetMembersAsync(branch)).First(m=>m.MemberStatus==1);
                var ledger=await (from m in db.Map_SuspenseAccounts join l in db.Fin_Ledger on m.Led_Id equals l.Led_Id
                    where m.BrCode==branch && l.BrCode==branch && !l.Led_Delete && m.Sus_Type==1
                    orderby l.Led_Id select l.Led_Id).FirstOrDefaultAsync();
                if (ledger==0)
                {
                    Console.WriteLine(branch+" using temporary debtor mapping");
                    ledger=await db.Fin_Ledger.Where(l=>l.BrCode==branch && !l.Led_Delete &&
                        !db.Map_SuspenseAccounts.Any(m=>m.Led_Id==l.Led_Id)).Select(l=>l.Led_Id).FirstAsync();
                    db.Map_SuspenseAccounts.Add(new(){BrCode=branch,Led_Id=ledger,Led_Name="Rollback test",Sus_Type=1});
                    await db.SaveChangesAsync();
                }
                async Task Movement(double payment,double receipt)
                {
                    var row=new Mem_Trn{BrCode=branch,Mem_Id=member.MemId,Led_Id=ledger,Trn_Type=1,
                        Trn_Date=date,Usr_Id=user,Yr_Id=year,Pmt_Amt=payment,Rpt_Amt=receipt,Voc_Status="V"};
                    await work.FinalDemand.AssignSundryAsync(branch,[row]);
                    db.Mem_Trn.Add(row);
                    await db.SaveChangesAsync();
                }
                await Movement(123.45,0);
                var saved=await demand.SaveCalculationAsync(due,ctx);
                Check(saved.Success,branch+" preliminary "+saved.Message);
                await Movement(0,123.45);
                savedId=saved.DemandId;
                sundry=(await work.EcsDemand.GetLinesAsync(savedId,branch,false)).Where(l=>l.Demand_Type=="S").ToList();
                Check(sundry.Any(l=>l.Debtor_Total==123.45),branch+" test sundry saved");
                Check(!await db.Loan_Trn.AnyAsync(l=>l.Demand_Id==savedId && l.BrCode==branch),branch+" preliminary unposted");
            }
            if (preliminary)
            {
                fixture.FailCommit=true;
                var rejected=await calendar.DayEndProcess(process);
                fixture.FailCommit=false;
                db.ChangeTracker.Clear();
                Check(!rejected && process.Message?.Contains("test failure")==true &&
                    (await work.EcsDemand.GetLiveMastersAsync(branch,1)).Single().Demand_Id==savedId &&
                    await work.EcsDemand.GetOpenBusinessDayAsync(branch)==date &&
                    !await db.Mem_Trn.AnyAsync(t=>t.BrCode==branch && t.Trn_Date==due && t.Status=="D" && t.Demand_Amt>0),
                    branch+" late failure restores preliminary and open day: "+process.Message);
            }
            var ok=await calendar.DayEndProcess(process);
            Check(ok,branch+" month-end "+date.ToString("yyyy-MM-dd")+" "+process.Message);
            var final=(await work.EcsDemand.GetLiveMastersAsync(branch,1)).Single();
            var id=final.Demand_Id;
            Check(final.IsDemandUpdated && id!=savedId && final.DemandDate==due && final.Ecs41_Origin==null
                && await work.EcsDemand.GetOpenBusinessDayAsync(branch)==null,branch+" new posted demand and day closed");
            var lines=await work.EcsDemand.GetLinesAsync(id,branch,false);
            var loans=await db.Loan_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Demand_Id==id).ToListAsync();
            var deposits=await db.Deposit_Trn.CountAsync(t=>t.BrCode==branch && t.Demand_Id==id);
            var rds=await db.TermDeposit_Trn.CountAsync(t=>t.BrCode==branch && t.Demand_Id==id);
            Check(loans.Count>0 && loans.Sum(t=>t.IntCalc_Amt)>0 &&
                loans.All(t=>t.Trn_Date==due && t.IntCalc_Amt==lines.Single(l=>l.Loan_Id==t.Loan_Id && l.Demand_Type=="L").Loan_Int_Current),
                $"{branch} loans {loans.Count}, deposits {deposits}, RDs {rds}, existing loan interest");
            Check(lines.Count(l=>l.Demand_Type=="S")==sundry.Count && await db.Fin_Voucher.CountAsync()==vouchers
                && await db.EcsInterestEvent.CountAsync()==events && !await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),
                $"{branch} sundry {sundry.Count}, no vouchers or daily interest");
            var posted=await db.Mem_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Trn_Date==due && t.Status=="D" && t.Demand_Amt>0).ToListAsync();
            Check(posted.Count==sundry.Count && sundry.All(l=>posted.Count(t=>t.Mem_Id==l.Mem_Id && t.Led_Id==l.Debtor_Led_Id
                && t.Demand_Amt==(decimal)l.Debtor_Total && t.Pmt_Amt==0 && t.Rpt_Amt==0)==1),branch+" debtor demand only");
            await tx.RollbackToSavepointAsync("fixture");
        }
    }
    finally { await tx.RollbackAsync(); db.ChangeTracker.Clear(); Console.WriteLine(branch+" rolled back"); }
}

sealed class TestWork(CSISContext context,IDbContextTransaction outer) : UnitOfWork(context),IUnitOfWork
{
    void IUnitOfWork.BeginTransaction()=>outer.CreateSavepoint("app");
    public bool FailCommit { get; set; }
    void IUnitOfWork.CommitTransaction()
    {
        if (FailCommit) throw new InvalidOperationException("test failure");
        outer.ReleaseSavepoint("app");
    }
    void IUnitOfWork.RollBack()=>outer.RollbackToSavepoint("app");
}
