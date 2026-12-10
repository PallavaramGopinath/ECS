using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Infin8.Coapp.API.Controllers;

[ApiController]
[Route("api/ecssharecapitalsetup")]
[Authorize(Roles = "Admin,Maker,Checker")]
public class EcsShareCapitalSetupController : ControllerBase
{
    readonly IEcsShareCapitalSetupHandler _handler;
    readonly ILogger<EcsShareCapitalSetupController> _logger;
    public EcsShareCapitalSetupController(IEcsShareCapitalSetupHandler handler, ILogger<EcsShareCapitalSetupController> logger)
    {
        _handler = handler;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode)) return Unauthorized();
        try
        {
            if (!await _handler.IsEcsAsync(user.BrCode)) return StatusCode(403, new { Message = "This setup is available only for ECS societies." });
            return Ok(await _handler.GetAsync(user.BrCode));
        }
        catch (Exception ex) { return SetupError(ex); }
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Save(EcsShareCapitalSetupSaveVM request)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode)) return Unauthorized();
        try
        {
            if (!await _handler.IsEcsAsync(user.BrCode)) return StatusCode(403, new { Message = "This setup is available only for ECS societies." });
            var result = await _handler.SaveAsync(request, new EcsUserContextVM
            {
                BrCode = user.BrCode, UsrId = user.UserId, YrId = user.YrId,
                CurrentDate = user.CurrentDate, YrBeginningDate = user.YrBeginningDate, YrEndDate = user.YrEndDate
            });
            if (result.Success) return Ok(result);
            return StatusCode(result.IsConflict ? 409 : 400, result);
        }
        catch (Exception ex) { return SetupError(ex); }
    }

    private ObjectResult SetupError(Exception exception)
    {
        var pg = exception.GetBaseException() as PostgresException;
        if (pg?.SqlState is "42P01" or "42703")
            return StatusCode(503, new { Message = "Share-capital setup is unavailable in this database. Apply 38-sharecapital-on-ecs-loans.sql and reload." });
        if (pg?.SqlState is "55P03" or "40001" or "40P01" or "23505")
            return StatusCode(409, new { Message = "Another user changed setup at the same time. Reload, review and save again." });
        // Log identifiers only; never return database/configuration details to the browser.
        _logger.LogError("Share-capital setup failed ({ExceptionType}, SQL state {SqlState}).", exception.GetType().Name, pg?.SqlState);
        return StatusCode(500, new { Message = "Share-capital setup could not be loaded or saved. Please try again." });
    }
}
