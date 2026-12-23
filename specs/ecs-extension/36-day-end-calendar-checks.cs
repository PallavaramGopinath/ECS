#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/36-day-end-calendar-checks.cs   (no database)
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;

void Check(bool valid,string message)
{
    if (!valid) throw new Exception(message);
    Console.WriteLine("PASS "+message);
}
var day=new DateTime(2026,11,26);
List<Business_Day> Days(params int[] dates) => dates.Select(d => new Business_Day {
    Calendar_Date=new(2026,11,d), Yr_Id=5, Calendar_Status=d is 28 or 29 ? "H" : "N" }).ToList();
string? Problem(List<Business_Day> days) => EcsDepositInterestHandler.CalendarProblem(day,5,days);

Check(Problem(Days(26,27,28,29,30))==null,"complete calendar with holidays");
Check(Problem(Days(26,28,29))=="The branch calendar has no entry for 27-11-2026, 30-11-2026.","missing dates named");
var wrong=Days(26,27,28,29,30);
wrong[4].Yr_Id=4;
Check(Problem(wrong)=="The branch calendar has a different financial year for 30-11-2026.","wrong year named");
Check(EcsDepositInterestHandler.CalendarProblem(new(2026,11,30),5,Days(30))==null,"month-end day alone");
