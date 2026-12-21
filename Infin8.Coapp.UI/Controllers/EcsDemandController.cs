using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.API.Controllers
{
    /// <summary>
    /// ECS Demand Calculation (spec 12). BrCode / user / year / business day come from the caller's claims;
    /// every endpoint is gated server-side to ECS societies.
    /// </summary>
    [Route("api/ecsdemand")]
    [ApiController]
    [Authorize]
    public class EcsDemandController : ControllerBase
    {
        readonly IEcsDemandHandler _demandHandler;
        readonly IGeneralHandler _generalHandler;

        public EcsDemandController(IEcsDemandHandler demandHandler, IGeneralHandler generalHandler)
        {
            _demandHandler = demandHandler;
            _generalHandler = generalHandler;
        }

        private EcsUserContextVM UserContext()
        {
            var u = this.GetUserInfoDto();
            return new EcsUserContextVM
            {
                UsrId = u.UserId,
                YrId = u.YrId,
                BrCode = u.BrCode ?? "",
                CurrentDate = u.CurrentDate == DateTime.MinValue ? DateTime.Today : u.CurrentDate,
                YrBeginningDate = u.YrBeginningDate,
                YrEndDate = u.YrEndDate
            };
        }

        private async Task<bool> IsEcsAsync(string brCode)
        {
            if (string.IsNullOrEmpty(brCode)) return false;
            try
            {
                var society = await _generalHandler.GetSocietyData(brCode);
                return (society?.Bank_Type ?? 0).ToInstitutionType() == InstitutionType.ECS;
            }
            catch
            {
                return false;
            }
        }

        private ObjectResult NotEcs() =>
            StatusCode(StatusCodes.Status403Forbidden,
                new EcsDemandResultVM { Success = false, Message = "ECS Demand Calculation is available only to ECS societies." });

        private ObjectResult ServerError(Exception ex)
        {
            Console.WriteLine(ex);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new EcsDemandResultVM { Success = false, Message = ex.Message });
        }

        private async Task<ActionResult> Run<T>(Func<EcsUserContextVM, Task<T>> action)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var result = await action(ctx);
                if (result is EcsDemandResultVM { Success: false } failed) return BadRequest(failed);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpGet("State")]
        public Task<ActionResult> State() => Run(ctx => _demandHandler.GetStateAsync(ctx));

        [Authorize(Roles="Admin,Maker,Checker")]
        [ResponseCache(NoStore=true)]
        [HttpGet("SalaryLists")]
        public Task<ActionResult> SalaryLists() => Run(ctx=>_demandHandler.SalaryListsAsync(ctx.BrCode));

        [Authorize(Roles="Admin,Maker,Checker")]
        [ResponseCache(NoStore=true)]
        [HttpGet("SalaryLists/{id:decimal}/{office:decimal}/{version:long}/{format}")]
        public async Task<ActionResult> SalaryCopy(decimal id,decimal office,long version,string format)
        {
            var ctx=UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            if (format is not ("html" or "xlsx")) return BadRequest();
            var copy=await _demandHandler.SalaryCopyAsync(ctx.BrCode,id,office,version,format=="xlsx");
            if (copy==null) return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";
            return File(copy,format=="xlsx" ? Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType : "text/html; charset=utf-8");
        }

        [Authorize(Roles="Admin,Maker,Checker")]
        [HttpPost("SalaryLists/dispatch")]
        public Task<ActionResult> Dispatch([FromBody] SalaryDispatchVM request) =>
            Run(ctx=>_demandHandler.ConfirmDispatchAsync(request,ctx));

        [Authorize(Roles="Admin,Maker,Checker")]
        [HttpGet("ReportHistory")]
        public Task<ActionResult> ReportHistory() => Run(ctx => _demandHandler.GetReportHistoryAsync(ctx));

        [HttpPost("Preview")]
        public Task<ActionResult> Preview([FromBody] EcsDemandRequestVM request) =>
            Run(ctx => _demandHandler.PreviewAsync(request.DueDate, ctx));

        [HttpGet("Lines/{demandId}")]
        public async Task<ActionResult> Lines(decimal demandId)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var summary = await _demandHandler.GetSavedSummaryAsync(demandId, ctx.BrCode);
                if (summary != null)
                    summary.SocietyName = (await _generalHandler.GetSocietyData(ctx.BrCode))?.Bank_Name;
                return summary == null ? NotFound() : Ok(summary);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpPost("Save")]
        public Task<ActionResult> Save([FromBody] EcsDemandRequestVM request) =>
            Run(ctx => _demandHandler.SaveCalculationAsync(request.DueDate, ctx));

        [HttpPost("Post/{demandId}")]
        public Task<ActionResult> Post(decimal demandId) => Run(ctx => _demandHandler.PostAsync(demandId, ctx));

        [HttpPost("DeleteCalculation/{demandId}")]
        public Task<ActionResult> DeleteCalculation(decimal demandId) =>
            Run(ctx => _demandHandler.DeleteCalculationAsync(demandId, ctx));

        // ----- stop demand -----

        [HttpGet("StopList")]
        public Task<ActionResult> StopList([FromQuery] DateTime dueDate) =>
            Run(ctx => _demandHandler.GetStopListAsync(dueDate, ctx.BrCode));

        [HttpGet("StopPreview")]
        public async Task<ActionResult> StopPreview([FromQuery] string memberNo, [FromQuery] DateTime dueDate)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var member = await _demandHandler.PreviewStopAsync(memberNo, dueDate, ctx);
                return member == null
                    ? NotFound(new EcsDemandResultVM { Message = $"No open member {memberNo} in this branch." })
                    : Ok(member);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpPost("Stop")]
        public Task<ActionResult> Stop([FromBody] EcsStopDemandRequestVM request) =>
            Run(ctx => _demandHandler.AddStopAsync(request, ctx));

        [HttpPost("Unstop/{stopId}")]
        public Task<ActionResult> Unstop(decimal stopId) => Run(ctx => _demandHandler.RemoveStopAsync(stopId, ctx));

        // ----- delete demand for expired members -----

        [HttpGet("ExpiredMember")]
        public async Task<ActionResult> ExpiredMember([FromQuery] string memberNo)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var vm = await _demandHandler.GetExpiredMemberAsync(memberNo ?? "", ctx.BrCode);
                return vm == null
                    ? NotFound(new EcsDemandResultVM { Message = $"No member {memberNo} in this branch." })
                    : Ok(vm);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpGet("ExpiredLoanRows/{loanId}")]
        public async Task<ActionResult> ExpiredLoanRows(decimal loanId)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var vm = await _demandHandler.GetExpiredLoanRowsAsync(loanId, ctx.BrCode);
                return vm == null
                    ? NotFound(new EcsDemandResultVM { Message = "The loan's member is not marked as expired." })
                    : Ok(vm);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpPost("ExpiredDelete/{trnId}")]
        public Task<ActionResult> ExpiredDelete(decimal trnId) =>
            Run(ctx => _demandHandler.DeleteExpiredDemandRowAsync(trnId, ctx));

        [HttpPost("ExpiredRevoke/{trnId}")]
        public Task<ActionResult> ExpiredRevoke(decimal trnId) =>
            Run(ctx => _demandHandler.RevokeExpiredDeletionAsync(trnId, ctx));

        [HttpPost("DeletePosted/{demandId}")]
        public Task<ActionResult> DeletePosted(decimal demandId) =>
            Run(ctx => _demandHandler.DeletePostedAsync(demandId, ctx));
    }
}
