using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualBasic;

namespace Infin8.Coapp.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class BusinessDayController : ControllerBase
    {
        readonly ICalendarHandler _calendarHandler;
        readonly IStagingBalanceHandler _stagingBalanceHandler;
        public BusinessDayController(ICalendarHandler calendarHandler, IStagingBalanceHandler stagingBalanceHandler)
        {
            _calendarHandler = calendarHandler;
            _stagingBalanceHandler = stagingBalanceHandler;
        }
        [Authorize(Roles = "Admin")]
        [HttpGet("calendar-year/{startYear:int}")]
        public async Task<ActionResult<CalendarYearVM>> GetCalendarYear(int startYear)
        {
            if (startYear < 1900 || startYear > 9998) return BadRequest("Invalid financial year.");
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode)) return Unauthorized();
            return Ok(await _calendarHandler.GetCalendarYearAsync(user.BrCode, new DateTime(startYear, 4, 1)));
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("calendar-year/{startYear:int}")]
        public async Task<ActionResult<CalendarYearVM>> CreateCalendarYear(int startYear)
        {
            if (startYear < 1900 || startYear > 9998) return BadRequest("Invalid financial year.");
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.UserId == 0) return Unauthorized();
            var result = await _calendarHandler.CreateCalendarYearAsync(user.BrCode, new DateTime(startYear, 4, 1), user.UserId);
            if (!result.Created) return Conflict(result);
            return Ok(result);
        }
        [HttpGet]
        [Route("VerifyDate/{brCode}")]
        public async Task<ActionResult<bool>> VerifyDayBegin(string brCode)
        {
            var result = await _calendarHandler.VerifyDayBegin(brCode);
            return Ok(result);
        }

        [HttpGet]
        [Route("GetCurrentDate/{brCode}")]
        public async Task<ActionResult<DateTime>> GetCurrentDate(string brCode)
        {
            DateTime currentDate = DateTime.Now;
            currentDate = await _calendarHandler.GetCurrentDate(brCode);
            return Ok(currentDate);
        }

        [Authorize(Roles = "Admin")]
        [HttpGet("day-end/preview")]
        [ResponseCache(NoStore=true)]
        public async Task<ActionResult<DayEndPreview>> Preview()
        {
            var user=this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.UserId<=0 || user.YrId<=0) return Forbid();
            try
            {
                return Ok(await _calendarHandler.PreviewCloseAsync(new DtoDayProcess {
                    BrCode=user.BrCode, Created_By=user.UserId, YrId=user.YrId, ProcessDate=user.CurrentDate.Date }));
            }
            catch (InvalidOperationException ex) when (ex.InnerException==null && !ex.Message.Contains("password",StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { errorMessage=ex.Message });
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpGet("day-end/result/{day}")]
        [ResponseCache(NoStore=true)]
        public async Task<ActionResult<DayEndResult>> Result(DateOnly day)
        {
            var user=this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.UserId<=0) return Forbid();
            var result=await _calendarHandler.CompletedAsync(user.BrCode,day);
            return result==null ? NotFound() : Ok(result);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [Route("day-end")]
        public async Task<ActionResult<bool>> DayEndProcess([FromBody] DtoDayProcess dayProcess)
        {
            var user = this.GetUserInfoDto();
            if (user.UserId<=0 || user.YrId<=0 || user.BrCode != dayProcess.BrCode || user.YrId != dayProcess.YrId ||
                user.CurrentDate.Date != dayProcess.ProcessDate || string.IsNullOrEmpty(user.BrCode)) return Forbid();
            dayProcess.Created_By = user.UserId;
            dayProcess.Message = null;
            dayProcess.Completion=null;
            var result = await _calendarHandler.DayEndProcess(dayProcess);
            if (result && dayProcess.Completion!=null) return Ok(dayProcess.Completion);
            if (result && !string.IsNullOrEmpty(dayProcess.Message))
                Response.Headers["X-Deposit-Warning"] = Uri.EscapeDataString(dayProcess.Message[..Math.Min(500, dayProcess.Message.Length)]);
            if(result )
                return Ok(result);
            // The handler records why it stopped on dayProcess.Message; show that rather than a generic error.
            return StatusCode(500, new { errorMessage = string.IsNullOrWhiteSpace(dayProcess.Message)
                ? "error in day end process" : dayProcess.Message });
        }

        [Authorize(Roles = "Admin")]
        [HttpPut]
        [Route("UpdateDayBegin/{currentDate}/{brCode}")]
        public async Task<ActionResult<int>> UpdateDayBegin(DateTime currentDate, string brCode)
        {
            // The login decides the branch; a URL naming another one is refused.
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.BrCode != brCode) return Forbid();
            int result = 0;
            result = await _calendarHandler.UpdateCalendarStatus(currentDate, user.BrCode, "B");
            return Ok(result);
        }

        [HttpGet]
        [Route("Getledgerbalance/{yrId:decimal}/{accountingDate}/{fromDate}/{toDate}/{created_By:decimal}/{brCode}")]
        public async Task<ActionResult<List<DtoAccountsBalance>>> GetStagingBalance(decimal yrId, string accountingDate, string fromDate, string toDate, decimal created_By, string brCode)
        {
            List<DtoAccountsBalance> balanceList = new();

            DateTime.TryParse(accountingDate, out DateTime accountingDateFormated);
            DateTime.TryParse(fromDate, out DateTime fromDateFormated);
            DateTime.TryParse(toDate, out DateTime toDateFormated);
            var balance = await _stagingBalanceHandler.GetStagingBalance(yrId, accountingDateFormated, fromDateFormated, toDateFormated, created_By, brCode!);
            if (balance != null && balance.Any())
            {
                balanceList = balance.ToList();
                return Ok(balanceList);
            }
            else
            {
                return NotFound();
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpGet]
        [Route("day-begin/{brCode}")]
        public async Task<ActionResult<DateTime>> GetDayBeginDate(string brCode)
        {
            // The login decides the branch; a URL naming another one is refused.
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.BrCode != brCode) return Forbid();
            try
            {
                var result = await _calendarHandler.DayBeginProcess(user.BrCode);
                return Ok(result.Date);
            }
            catch (InvalidOperationException ex) when (ex.InnerException==null && !ex.Message.Contains("password",StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { errorMessage=ex.Message });
            }
        }
    }
}
