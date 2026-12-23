using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Infin8.Coapp.API.Controllers;

/// <summary>Ledgers offered for manual deduction on ECS Loan Sanction (spec 43 §4). Branch and user come from claims.</summary>
[ApiController]
[Route("api/ecssanctiondeductions")]
[Authorize(Roles = "Admin,Maker,Checker")]
public class EcsSanctionDeductionsController : ControllerBase
{
    readonly IEcsSanctionDeductionsHandler _handler;
    readonly IEcsShareCapitalSetupHandler _society;
    readonly ILogger<EcsSanctionDeductionsController> _logger;

    public EcsSanctionDeductionsController(IEcsSanctionDeductionsHandler handler, IEcsShareCapitalSetupHandler society,
        ILogger<EcsSanctionDeductionsController> logger)
    {
        _handler = handler;
        _society = society;
        _logger = logger;
    }

    [HttpGet]
    public Task<IActionResult> Get() => RunAsync(async ctx => Ok(await _handler.GetSetupAsync(ctx.BrCode)));

    [HttpGet("Active")]
    public Task<IActionResult> Active() => RunAsync(async ctx => Ok(await _handler.GetActiveAsync(ctx.BrCode)));

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public Task<IActionResult> Save(EcsSanctionDeductionVM vm) => RunAsync(async ctx =>
    {
        var result = await _handler.SaveAsync(vm, ctx);
        return result.Success ? Ok(result) : BadRequest(result);
    });

    private async Task<IActionResult> RunAsync(Func<EcsUserContextVM, Task<IActionResult>> action)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode)) return Unauthorized();
        try
        {
            if (!await _society.IsEcsAsync(user.BrCode)) return Failure(403, "Sanction deductions are available only for ECS societies.");
            return await action(new EcsUserContextVM { BrCode = user.BrCode, UsrId = user.UserId, YrId = user.YrId });
        }
        catch (Exception ex)
        {
            if (EcsSanctionDeductionsHandler.IsMissingTable(ex)) return Failure(503, EcsSanctionDeductionsHandler.MissingTableMessage);
            var state = (ex.GetBaseException() as PostgresException)?.SqlState;
            if (state is "55P03" or "40001" or "40P01" or "23505")
                return Failure(409, "Another user changed the list at the same time. Reload and try again.");
            _logger.LogError(ex, "Sanction deductions failed.");
            return Failure(500, "Sanction deductions could not be loaded or saved. Please try again.");
        }
    }

    private ObjectResult Failure(int status, string message) =>
        StatusCode(status, new EcsSanctionDeductionSaveResultVM { Message = message });
}
