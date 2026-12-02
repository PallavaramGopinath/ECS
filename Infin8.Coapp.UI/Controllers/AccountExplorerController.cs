using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers;

[ApiController, Route("api/account-explorer"), Authorize(Roles = "Admin,Maker,Checker")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AccountExplorerController(IAccountsHandler accounts) : ControllerBase
{
    [HttpGet("ledgers")]
    public Task<IResult> Ledgers(DateOnly asOf) =>
        Read(asOf, (u, end) => accounts.ExplorerLedgers(u.BrCode!, u.YrId, u.YrBeginningDate, end));

    [HttpGet("ledgers/{ledgerId:decimal}/days")]
    public Task<IResult> Days(decimal ledgerId, DateOnly asOf) =>
        Read(asOf, (u, end) => accounts.ExplorerDays(u.BrCode!, u.YrId, u.YrBeginningDate, end, ledgerId));

    [HttpGet("ledgers/{ledgerId:decimal}/vouchers")]
    public Task<IResult> Vouchers(decimal ledgerId, DateOnly day) =>
        Read(day, (u, date) => accounts.ExplorerVouchers(u.BrCode!, u.YrId, date, date, ledgerId));

    [HttpGet("vouchers/{voucherId:decimal}")]
    public Task<IResult> Voucher(decimal voucherId, DateOnly day) =>
        Read(day, (u, date) => accounts.ExplorerVoucher(u.BrCode!, u.YrId, date, date, voucherId));

    [HttpGet("vouchers/{voucherId:decimal}/print/{side}")]
    public Task<IResult> PrintVoucher(decimal voucherId, VoucherSide side, DateOnly day, [FromServices] IGeneralHandler general) =>
        InPeriod(day, async (user, date) =>
        {
            var voucher = await accounts.ExplorerVoucher(user.BrCode!, user.YrId, date, date, voucherId, forPrint: true);
            bool receipt = side == VoucherSide.Receipt;
            if (voucher == null || voucher.Amount <= 0 || !(receipt ? voucher.HasReceipt : voucher.HasPayment))
                return Results.Text("This issued voucher is unavailable.", statusCode: StatusCodes.Status404NotFound);

            decimal postedAmount = Math.Round((decimal)voucher.Amount, 2);
            if (Math.Round(voucher.Total(receipt), 2) <= 0 || (voucher.Voc_Type == 2 &&
                (Math.Round(voucher.Total(true), 2) != postedAmount || Math.Round(voucher.Total(false), 2) != postedAmount)))
                return Results.Text("The posted voucher totals need review before printing.", statusCode: StatusCodes.Status409Conflict);

            return new RazorComponentResult<PostedVoucherPrint>(new
            {
                Voucher = voucher, SocietyName = await general.GetSocietyName(user.BrCode!), Side = side
            });
        });

    private Task<IResult> Read<T>(DateOnly day, Func<UserInfoDto, DateTime, Task<T>> query) =>
        InPeriod(day, async (user, date) =>
        {
            var result = await query(user, date);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

    private async Task<IResult> InPeriod(DateOnly day, Func<UserInfoDto, DateTime, Task<IResult>> read)
    {
        var user = this.GetUserInfoDto();
        if (string.IsNullOrWhiteSpace(user.BrCode) || user.YrId <= 0) return Results.Forbid();
        var date = day.ToDateTime(TimeOnly.MinValue);
        if (date < user.YrBeginningDate.Date || date > user.YrEndDate.Date || date > user.CurrentDate.Date)
            return Results.BadRequest("Choose a date in the financial year on or before the branch business date.");

        return await read(user, date);
    }
}
