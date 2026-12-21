using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace API.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Roles = "Admin,Maker,Checker")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class DashboardController(IDashboardMemberHandler dashboard, EcsDepositInterestHandler interest) : Controller
{
    private string Branch => User.FindFirst("BrCode")?.Value ?? "";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var args = context.ActionArguments;
        if (string.IsNullOrWhiteSpace(Branch) || (args.TryGetValue("brCode", out var branch) && !Equals(branch, Branch)))
            context.Result = Forbid();
        else if (args.TryGetValue("fromDate", out var from) && args.TryGetValue("toDate", out var to)
            && from is DateTime start && to is DateTime end && start.Date > end.Date)
            context.Result = BadRequest("The start date must be on or before the end date.");
    }

    [HttpGet("search-members")]
    public async Task<ActionResult<List<SanctionMemberMatch>>> SearchMembers([FromQuery] string term)
    {
        if (string.IsNullOrWhiteSpace(term)) return BadRequest();
        return await dashboard.SearchMembersAsync(term.Trim(), Branch);
    }

    [HttpGet("portfolio/{id:decimal}/{fromDate}/{toDate}")]
    public async Task<ActionResult<MemberPortfolio>> Portfolio(decimal id, DateTime fromDate, DateTime toDate)
    {
        var member = await dashboard.GetMemberDataDashBoard(id, Branch);
        if (member.Mem_Id == 0) return NotFound();
        return new MemberPortfolio(member, dashboard.DashboardAccounts(id, fromDate.Date, toDate.Date, Branch),
            await dashboard.GetMemberDashBoardLoans(id, fromDate.Date, toDate.Date, Branch),
            await dashboard.GetMemberDashBoardTDs(id, fromDate.Date, toDate.Date, Branch))
            { MemberInterest=await interest.DepositEnquiryAsync(Branch,toDate,null,id) };
    }

    [HttpGet("~/api/Member/Dashboard/{id:decimal}/{fromDate}/{toDate}/{brCode}")]
    [HttpGet("get-member-dashboard-acoount/{id:decimal}/{fromDate}/{toDate}/{brCode}")]
    public ActionResult<List<MemberDashBoardAccountsDto>> GetMemberDashBoardAccounts(decimal id, DateTime fromDate, DateTime toDate, string brCode)
        => dashboard.DashboardAccounts(id, fromDate.Date, toDate.Date, Branch);

    [HttpGet("get-member-dashboard-loans/{id:decimal}/{fromDate}/{toDate}/{brCode}")]
    public async Task<ActionResult<List<MemberDashBoardLoans>>> GetMemberDashBoardLoans(decimal id, DateTime fromDate, DateTime toDate, string brCode)
        => await dashboard.GetMemberDashBoardLoans(id, fromDate.Date, toDate.Date, Branch);

    [HttpGet("get-member-dashboard-td/{id:decimal}/{fromDate}/{toDate}/{brCode}")]
    public async Task<ActionResult<List<MemberDashBoardTD>>> GetMemberDashBoardTDs(decimal id, DateTime fromDate, DateTime toDate, string brCode)
        => await dashboard.GetMemberDashBoardTDs(id, fromDate.Date, toDate.Date, Branch);

    [HttpGet("get-member-dashboard/{id:decimal}/{brCode}")]
    public async Task<ActionResult<MemberDetailsVM2>> GetMemberDashBoard(decimal id, string brCode)
    {
        var member = await dashboard.GetMemberDataDashBoard(id, Branch);
        return member.Mem_Id == 0 ? NotFound() : member;
    }

    [HttpGet("dashboard-accounts-ledger/{memId:decimal}/{trnType:int}/{fromDate}/{toDate}/{brCode}")]
    public async Task<ActionResult<List<MemberLedgerVM>>> GetMemberDashboardAccounts(decimal memId, int trnType,
        DateTime fromDate, DateTime toDate, string brCode)
        => await dashboard.GetMemberLedger(memId, trnType, fromDate.Date, toDate.Date, Branch);

    // The WinForms share and SB registers cover the entire account history.
    [HttpGet("register/{memId:decimal}/{trnType:int}")]
    public async Task<ActionResult<List<MemberLedgerVM>>> Register(decimal memId, int trnType)
    {
        if (trnType is not (3 or 7)) return BadRequest();
        return await dashboard.GetMemberLedger(memId, trnType, DateTime.MinValue, DateTime.MaxValue.Date, Branch);
    }

    [HttpGet("dashboard-loan-ledger/{loanId:decimal}/{fromDate}/{toDate}/{brCode}")]
    public async Task<ActionResult<LoanLedgerVM>> GetMemberDashboardLoans(decimal loanId, DateTime fromDate, DateTime toDate, string brCode)
    {
        var ledger = await dashboard.GetLoanLedger(loanId, fromDate.Date, toDate.Date, Branch);
        return ledger.Header?.SchemeId > 0 ? ledger : NotFound();
    }

    [HttpGet("dashboard-td-ledger/{tdId:decimal}/{fromDate}/{toDate}/{brCode}")]
    public async Task<ActionResult<TDLedgerVM>> GetMemberDashboardTd(decimal tdId, DateTime fromDate, DateTime toDate, string brCode)
    {
        var ledger = await dashboard.GetTDLedgerVM(tdId, fromDate.Date, toDate.Date, Branch);
        return ledger.TDMaster == null ? NotFound() : ledger;
    }
}
