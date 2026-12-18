using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers;

[ApiController]
[Route("api/member-deposit-payment")]
[Authorize(Roles = "Admin,Maker,Checker")]
public sealed class MemberDepositPaymentController(MemberDepositPaymentHandler handler) : ControllerBase
{
    [HttpGet("preview/{memberId:decimal}")]
    [Authorize(Roles = "Admin,Maker")]
    public async Task<ActionResult<MemberDepositPaymentVM>> Preview(decimal memberId)
    {
        var branch = this.GetUserInfoDto().BrCode;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        try { return Ok(await handler.PreviewAsync(memberId, branch)); }
        catch (EcsRecoveryException error) { return BadRequest(error.Message); }
    }

    [HttpPost("stage/{memberId:decimal}")]
    [Authorize(Roles = "Admin,Maker")]
    public async Task<ActionResult<decimal>> Stage(decimal memberId, MemberDepositPaymentRequest payment)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode)) return Forbid();
        try { return Ok(await handler.StageAsync(memberId, payment, user.BrCode, user.UserId)); }
        catch (EcsRecoveryException error) { return BadRequest(error.Message); }
    }

    [HttpPost("adjustment/{stagingId:decimal}")]
    [Authorize(Roles = "Admin,Maker")]
    public async Task<ActionResult> AddAdjustment(decimal stagingId, DtoStaging_Details line)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode)) return Forbid();
        try
        {
            await handler.EditAdjustmentAsync(stagingId, user.BrCode, user.UserId, User.IsInRole("Admin"),
                line.Related_Account_Id, line.Ledger_Id, line);
            return Ok();
        }
        catch (EcsRecoveryException error) { return BadRequest(error.Message); }
    }

    [HttpGet("history")]
    [Authorize(Roles = "Admin,Checker")]
    public async Task<ActionResult<List<MemberDepositPaymentHistoryItem>>> History([FromQuery] DateOnly date)
    {
        var branch = this.GetUserInfoDto().BrCode;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        if (date == default || date == DateOnly.MaxValue) return BadRequest("Select a valid business date.");
        return Ok(await handler.GetHistoryAsync(branch, date.ToDateTime(TimeOnly.MinValue)));
    }

    [HttpGet("staged/{stagingId:decimal}")]
    public async Task<ActionResult<MemberDepositPaymentStaging>> Staged(decimal stagingId)
    {
        var branch = this.GetUserInfoDto().BrCode;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        try
        {
            var entry = await handler.GetStagedAsync(stagingId, branch);
            return entry == null ? NotFound() : Ok(entry);
        }
        catch (EcsRecoveryException error) { return BadRequest(error.Message); }
    }
}
