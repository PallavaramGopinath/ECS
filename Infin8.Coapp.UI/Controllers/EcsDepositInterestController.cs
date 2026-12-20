using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers;

[ApiController, Route("api/ecs-deposit-interest"), Authorize(Roles="Admin,Checker,Maker")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public class EcsDepositInterestController(EcsDepositInterestHandler service, IGeneralHandler general) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Read(DateTime? date, string? export)
    {
        var u = this.GetUserInfoDto();
        var b = u.BrCode ?? "";
        if (!await service.CanView(b,u.UserId,u.Roles)) return Forbid();
        bool full = User.IsInRole("Admin") || User.IsInRole("Checker");
        var day = date?.Date ?? u.CurrentDate.Date;
        if (day > u.CurrentDate.Date || day.Year < 1900) return BadRequest("Choose a date through the business date.");
        if (export != null && !full) return Forbid();
        try
        {
            var schedule = await service.ScheduleAsync(b,day);
            if (export is null)
                return Ok(new { schedule, full, history=await service.HistoryAsync(b),
                    movements=await service.MovementsAsync(b,day),
                    later=full && schedule.Saved ? await service.LaterPaymentsAsync(b,schedule,u.CurrentDate.Date) : [] });
            if (export is not ("pdf" or "xlsx")) return BadRequest();
            var society = await general.GetSocietyData(b);
            var report = new TermDepositStatement(export,society.Bank_Name ?? "",society.Bank_Address,
                schedule.Saved ? "Annual deposit interest" : "Deposit interest preview",
                $"Business date {day:dd-MM-yyyy}   Interest through {schedule.Through:dd-MM-yyyy}",b);
            return File(report.Interest(schedule),export == "pdf" ? "application/pdf" :
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",$"DepositInterest-{day:yyyyMMdd}.{export}");
        }
        catch (EcsRecoveryException e) { return BadRequest(e.Message); }
    }
}
