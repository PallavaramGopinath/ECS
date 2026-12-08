using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.API.Controllers
{
    /// <summary>
    /// ECS society onboarding (spec 37). The onboarding gate in Program.cs lets a society that has not finished onboarding
    /// reach this controller and nothing else under /api. BrCode, user and year always come from the caller's claims.
    /// Templates and uploads are Admin-only; the handler also refuses them once onboarding is complete or for a society
    /// that is not ECS. A refusal comes back as 400 with <c>{ Message }</c>.
    /// </summary>
    [Route("api/onboarding")]
    [ApiController]
    [Authorize]
    public class OnboardingController : ControllerBase
    {
        /// <summary>Spec 37 §5.1: at most 10 MB per workbook.</summary>
        private const long MaxWorkbookBytes = OnboardingWorkbookReader.MaxFileBytes;

        readonly IOnboardingHandler _onboardingHandler;
        readonly IConfiguration _configuration;

        public OnboardingController(IOnboardingHandler onboardingHandler, IConfiguration configuration)
        {
            _onboardingHandler = onboardingHandler;
            _configuration = configuration;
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
                YrEndDate = u.YrEndDate,
                Roles = u.Roles.ToList()
            };
        }

        private async Task<ActionResult> Run(Func<EcsUserContextVM, Task<ActionResult>> action)
        {
            var ctx = UserContext();
            if (string.IsNullOrWhiteSpace(ctx.BrCode)) return Forbid();
            try
            {
                return await action(ctx);
            }
            catch (OnboardingException ex)
            {
                return BadRequest(new { Message = ex.Message });
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { Message = "Onboarding failed on the server. Try again, or tell your platform team." });
            }
        }

        private ActionResult Xlsx(OnboardingFile file) => File(file.Bytes, SingleSheetWorkbook.ContentType, file.FileName);

        /// <summary>The caller's society name and whether its onboarding is complete (§4).</summary>
        [HttpGet("Status")]
        public async Task<ActionResult<OnboardingStatusDto>> Status()
        {
            var brCode = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(brCode)) return Forbid();
            return Ok(await _onboardingHandler.GetStatusAsync(brCode));
        }

        /// <summary>The session and its steps (§3). Creates the session on the Admin's first visit.</summary>
        [HttpGet("Session")]
        public Task<ActionResult> Session() =>
            Run(async ctx => Ok(await _onboardingHandler.GetSessionAsync(ctx)));

        /// <summary>The template of a workbook (SETUP, LEDGERS). Setup is pre-filled from Onboarding:TemplateBrCode.</summary>
        [Authorize(Roles = "Admin")]
        [HttpGet("Template/{workbook}")]
        public Task<ActionResult> Template(string workbook) =>
            Run(async ctx => Xlsx(await _onboardingHandler.GetTemplateAsync(workbook, ctx, _configuration["Onboarding:TemplateBrCode"])));

        [Authorize(Roles = "Admin")]
        [HttpPost("Upload/{workbook}")]
        [RequestSizeLimit(MaxWorkbookBytes + 64 * 1024)]
        public Task<ActionResult> Upload(string workbook, IFormFile? file) =>
            Run(async ctx =>
            {
                if (file == null || file.Length == 0) return BadRequest(new { Message = "Choose the workbook to upload." });
                if (file.Length > MaxWorkbookBytes) return BadRequest(new { Message = "The file is larger than 10 MB." });
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer);
                var result = await _onboardingHandler.UploadAsync(workbook, buffer.ToArray(), file.FileName, ctx);
                return result.Success ? Ok(result) : BadRequest(result);
            });

        /// <summary>The workbook exactly as last uploaded (§14).</summary>
        [Authorize(Roles = "Admin")]
        [HttpGet("MyUpload/{workbook}")]
        public Task<ActionResult> MyUpload(string workbook) =>
            Run(async ctx => Xlsx(await _onboardingHandler.GetMyUploadAsync(workbook, ctx)));

        [HttpGet("Issues")]
        public Task<ActionResult> Issues(string? workbook, string? sheet, string? severity, int skip = 0, int take = 200) =>
            Run(async ctx => Ok(await _onboardingHandler.GetIssuesAsync(ctx, workbook, sheet, severity, skip, take)));

        /// <summary>The discrepancy report (§14): Summary, Errors, Warnings.</summary>
        [HttpGet("Report")]
        public Task<ActionResult> Report() =>
            Run(async ctx => Xlsx(await _onboardingHandler.GetReportAsync(ctx)));
    }
}
