using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers;

[ApiController, Route("api/account-explorer"), Authorize(Roles = "Admin,Maker,Checker")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AccountExplorerController(IAccountsHandler accounts) : ControllerBase
{
    [HttpGet("ledgers")]
    public Task<IActionResult> Ledgers(DateOnly asOf) =>
        Read(asOf, (u, end) => accounts.ExplorerLedgers(u.BrCode!, u.YrId, u.YrBeginningDate, end));

    [HttpGet("ledgers/{ledgerId:decimal}/days")]
    public Task<IActionResult> Days(decimal ledgerId, DateOnly asOf) =>
        Read(asOf, (u, end) => accounts.ExplorerDays(u.BrCode!, u.YrId, u.YrBeginningDate, end, ledgerId));

    [HttpGet("ledgers/{ledgerId:decimal}/vouchers")]
    public Task<IActionResult> Vouchers(decimal ledgerId, DateOnly day) =>
        Read(day, (u, date) => accounts.ExplorerVouchers(u.BrCode!, u.YrId, date, date, ledgerId));

    [HttpGet("vouchers/{voucherId:decimal}")]
    public Task<IActionResult> Voucher(decimal voucherId, DateOnly day) =>
        Read(day, (u, date) => accounts.ExplorerVoucher(u.BrCode!, u.YrId, date, date, voucherId));

    private async Task<IActionResult> Read<T>(DateOnly date, Func<UserInfoDto, DateTime, Task<T>> query)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode) || user.YrId <= 0) return Forbid();
        var end = date.ToDateTime(TimeOnly.MinValue);
        if (end < user.YrBeginningDate.Date || end > user.YrEndDate.Date || end > user.CurrentDate.Date)
            return BadRequest("Choose a date in the financial year on or before the branch business date.");

        var result = await query(user, end);
        return result is null ? NotFound() : Ok(result);
    }
}
