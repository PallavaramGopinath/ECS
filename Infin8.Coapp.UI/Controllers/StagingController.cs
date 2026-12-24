using Infin8.Coapp.Repository;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.UI.Client.Providers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.JSInterop;
using Microsoft.Reporting.Map.WebForms.BingMaps;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;

using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Infin8.Coapp.UI.Components;


namespace Infin8.Coapp.UI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class StagingController : ControllerBase
    {
        readonly IStagingMasterHandler _stagingMasterHandler;
        readonly IStagingDetailsHandler _stagingDetailsHandler;
        readonly ITransactionsHandler _transactionsHandler;
        readonly MemberDepositPaymentHandler _memberDepositPayment;
        
        public StagingController(IStagingMasterHandler stagingMasterHandler, IStagingDetailsHandler stagingDetailsHandler,
            ITransactionsHandler transactionsHandler, MemberDepositPaymentHandler memberDepositPayment)
        {
            //_stagingMasterHandler = stagingMasterHandler;
            _stagingDetailsHandler = stagingDetailsHandler;
            _transactionsHandler = transactionsHandler;
            _memberDepositPayment = memberDepositPayment;
            _stagingMasterHandler = stagingMasterHandler;
        }

        [HttpPost]
        [Route("AddStaging")]
        public async Task<ActionResult> AddStagingDetail([FromBody] DtoStaging_Details stagingDetails)
        {
            if (stagingDetails.Related_Account_Id == MemberDepositPaymentVM.AccountId)
                return BadRequest("Initiate the cancellation from Member Deposit Payment.");
            try
            {
                var result = await _stagingDetailsHandler.AddStagingDetails(stagingDetails, this.GetUserInfoDto());
                return result ? Ok() : BadRequest();
            }
            catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
        }

        [HttpPut("Narration")]
        [Authorize(Roles = "Admin,Maker,Checker")]
        public async Task<ActionResult> SaveNarration([FromBody] StagingNarrationVM line)
        {
            try
            {
                await _stagingDetailsHandler.SaveNarrationAsync(line, this.GetUserInfoDto());
                return Ok();
            }
            catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
            catch (InvalidOperationException) { return BadRequest("This transaction can no longer be changed. Reload the member."); }
        }

        [HttpPost]
        [Route("AddStagingForAccounting")]
        public async Task<ActionResult> AddStagingDetailForAccounting([FromBody] List<Staging_Details> stagingDetails)
        {
            if (stagingDetails.Any(line => line.Related_Account_Id == MemberDepositPaymentVM.AccountId))
                return BadRequest("Initiate the cancellation from Member Deposit Payment.");
            try
            {
                return await _stagingDetailsHandler.AddStagingForAccountTransaction(stagingDetails) ? Ok() : BadRequest();
            }
            catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
        }

        [HttpGet]
        [Route("GetInitiatedAccounts")]
        //[Route("GetInitiatedAccounts/{createdBy:decimal}/{createdDate:datetime}/{memId:decimal}/{stagingStatus}/{brCode}")]
        public async Task<ActionResult<List<AccountTransactionVM>>> GetInitiatedAccounts([FromQuery] string createdDate, [FromQuery] decimal memId, [FromQuery] string stagingStatus, [FromQuery] string brCode)
        {
            List<AccountTransactionVM> accList = new();
            if (!DateTime.TryParse(createdDate, out var transactionDate))
            {
                return BadRequest("Invalid date format");
            }
            var result = await _stagingDetailsHandler.GetAccountTransactions(transactionDate, memId, stagingStatus, brCode);
            if (result != null && result.Count > 0)
            {
                accList = result.ToList();
                return Ok(accList);
            }
            else return NotFound();
        }

        [HttpGet]
        [Route("GetCheckerDashboard")]
        public async Task<ActionResult<List<DtoCheckerDashboard>>> GetCheckerDashboard(
            [FromQuery] string createdDate,
            [FromQuery] string stagingStatus,
            [FromQuery] string brCode)
        {
            //List<DtoCheckerDashboard> checkerDashboardList = new();
            //var query = await _stagingDetailsHandler.GetCheckerDashboard(createdDate, stagingStatus, brCode);
            //if(query != null && query.Count >0) 
            //{ 
            //    checkerDashboardList = query.ToList();
            //    return Ok(checkerDashboardList);
            //}
            //else return NotFound();
            List<DtoCheckerDashboard> checkerDashboardList = new();
            if (!DateTime.TryParse(createdDate, out var transactionDate))
            {
                return BadRequest("Invalid date format");
            }

            var query = await _stagingDetailsHandler.GetCheckerDashboard(transactionDate, stagingStatus, brCode);
            //return query?.Count > 0 ? Ok(query) : NotFound();
            if (query != null)
            {
                checkerDashboardList = query.ToList();
                return Ok(checkerDashboardList);
            }
            else
            {
                return NotFound();
            }
            
        }

        [HttpGet]
        [Route("GetChekerDashboardById/{stagingId:decimal}")]
        public async Task<ActionResult<List<AccountTransactionVM>>> GetChekerDashboardById(decimal stagingId)
        {
            List<AccountTransactionVM> accList = new();
            var result = await _stagingDetailsHandler.GetChekerDashboardById(stagingId);
            if (result != null && result.Count > 0)
            {
                accList = result.ToList();
                return Ok(accList);
            }
            else return NotFound();
        }

        [HttpGet]
        [Route("GetStagingDetailsById/{stagingId:decimal}/{relatedAccountId:int}")]
        public async Task<ActionResult<Staging_Details>> GetStagingDetailsById(decimal stagingId, int relatedAccountId)
        {
            Staging_Details details = new Staging_Details();
            var result = await _stagingDetailsHandler.GetStagingDetailsById(stagingId, relatedAccountId);
            if (result != null)
            {
                details = result;
                return Ok(details);
            }
            else return NotFound();
        }

        [HttpGet]
        [Route("GetStagingDetailsListById/{stagingId:decimal}")]
        public async Task<ActionResult<List<DtoAccountTransactionRelatedData>>> GetStagingDetailsListById(decimal stagingId)
        {
            List<DtoAccountTransactionRelatedData> details = new();
            var result = await _stagingDetailsHandler.GetStagingDetailsListById(stagingId);
            if (result != null)
            {
                details = result.ToList();
                return Ok(details);
            }
            else return NotFound();
        }

        [HttpDelete]
        [Route("DeleteStaging/{stagingId:decimal}/{relatedAccountId:int}/{ledgerId:decimal}/{brCode}")]
        public async Task<ActionResult<bool>> DeleteStaging(decimal stagingId, int relatedAccountId, decimal ledgerId, string brCode)
        {
            if (relatedAccountId == MemberDepositPaymentVM.AccountId)
                return await MoveMemberSettlement(stagingId, "I", "R", "Maker");
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode) || user.BrCode != brCode) return Forbid();
            if (await _memberDepositPayment.IsSettlementAsync(stagingId, brCode))
            {
                var admin = User.IsInRole("Admin");
                if (!admin && !User.IsInRole("Maker")) return Forbid();
                try
                {
                    await _memberDepositPayment.EditAdjustmentAsync(stagingId, brCode, user.UserId, admin,
                        relatedAccountId, ledgerId, null);
                    return Ok(true);
                }
                catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
            }
            var result = await _stagingDetailsHandler.DeleteStagingDetailsByStagingId(stagingId, relatedAccountId, ledgerId, brCode);
            return Ok(result);
        }
        [HttpGet]
        [Route("VerifyTransactionExistsInStagingDetails/{memId:decimal}/{transactedDate}/{relatedAccountId:int}/{ledgerId:decimal}")]
        public async Task<ActionResult<int>> VerifyTransactionExistsInStagingDetails(decimal memId, string transactedDate, int relatedAccountId, decimal ledgerId)
        {
            var result = await _stagingDetailsHandler.IsAlreadyTransactedButNotVerifiedOrRejected(memId, transactedDate, relatedAccountId, ledgerId);
            return Ok(result);
        }

        [HttpGet]
        [Route("VerifyForFixedDepositLoanRecovery/{accountId:int}/{memId:decimal}/{createdDate}")]
        public async Task<ActionResult<bool>> VerifyForFixedDepositLoanRecovery(int accountId, decimal memId, string createdDate)
        {
            DateTime.TryParse(createdDate, out DateTime trnDate);
            var result = await _stagingDetailsHandler.VerifyForFixedDepositLoanRecovery(accountId, memId,trnDate );
            return Ok(result);
        }

        //[HttpPost]
        //[Route("UpdateStagingStatus")]

        [HttpPost]
        [Route("MakeStaging")]
        public async Task<ActionResult<bool>> MakeStagingDetails([FromBody] decimal stagingId)
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch)) return Forbid();
            if (await _memberDepositPayment.IsSettlementAsync(stagingId, branch))
                return await MoveMemberSettlement(stagingId, "I", "M", "Maker");
            try
            {
                return await _stagingDetailsHandler.MakeStagingDetails(stagingId, branch)
                    ? Ok(true) : BadRequest("This transaction is no longer available for submission.");
            }
            catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
        }

        [HttpPost]
        [Route("ApproveStaging")]
        [Authorize(Roles = "Admin,Checker")]
        public async Task<ActionResult<DtoVoucher>> ApproveStaging([FromBody] decimal stagingId)
        {
            var userInfoDto = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(userInfoDto.BrCode)) return Forbid();
            if (await _memberDepositPayment.IsSettlementAsync(stagingId, userInfoDto.BrCode))
            {
                try
                {
                    return Ok(await _memberDepositPayment.ApproveAsync(stagingId, userInfoDto.BrCode,
                        userInfoDto.UserId, User.IsInRole("Admin")));
                }
                catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
            }

            var staging = await _stagingMasterHandler.GetStagingMasterById(stagingId);
            if (staging.BrCode != userInfoDto.BrCode || staging.Staging_Status != "M")
                return BadRequest("This transaction is no longer pending approval in your branch.");

            var voucher = staging.Type?.Trim() switch
            {
                "Member Transaction" => await _transactionsHandler.SaveTransaction(stagingId, "MTRN", userInfoDto.UserId, userInfoDto.YrId,userInfoDto.BrCode),
                "Staff Transaction" => await _transactionsHandler.SaveTransaction(stagingId, "STRN", userInfoDto.UserId, userInfoDto.YrId,userInfoDto.BrCode),
                "Account Transaction" => await _transactionsHandler.SaveAccountTransaction(stagingId, "ACTR", userInfoDto.UserId, userInfoDto.YrId,userInfoDto.BrCode),
                _ => new DtoVoucher()
            };
            return voucher.Voc_Id > 0 ? Ok(voucher) : BadRequest(voucher.Message ?? "Failed to approve staging");
        }

        [Authorize(Roles = "Admin,Checker")]
        [HttpGet("Voucher/{vocId:decimal}")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IResult> Voucher(decimal vocId, [FromServices] IFinVoucherTrnHandler vouchers,
            [FromServices] IGeneralHandler general)
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch)) return Results.Forbid();

            var voucher = await vouchers.GetApprovedVoucherAsync(vocId, branch);
            if (voucher == null || voucher.Amount <= 0 || (!voucher.HasReceipt && !voucher.HasPayment))
                return Results.Text("This approved voucher is unavailable.", statusCode: StatusCodes.Status404NotFound);
            if ((voucher.HasReceipt && voucher.Total(true) <= 0) || (voucher.HasPayment && voucher.Total(false) <= 0))
                return Results.Text("The posted voucher totals need review before printing.", statusCode: StatusCodes.Status409Conflict);

            return new RazorComponentResult<PostedVoucherPrint>(new { Voucher = voucher, SocietyName = await general.GetSocietyName(branch) });
        }

        [HttpPost]
        [Route("RejectStaging")]
        public async Task<ActionResult<bool>> RejectStaging([FromBody] decimal stagingId)
        {
            var userInfoDto = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(userInfoDto.BrCode)) return Forbid();
            if (await _memberDepositPayment.IsSettlementAsync(stagingId, userInfoDto.BrCode))
                return await MoveMemberSettlement(stagingId, "M", "R", "Checker");
            var staging = await _stagingMasterHandler.GetStagingMasterById(stagingId);
            if (staging.BrCode != userInfoDto.BrCode) return Forbid();

            var checkedBy = userInfoDto.UserId;
            var yrId = userInfoDto.YrId;
            var result = await _transactionsHandler.RejectTransaction(stagingId, checkedBy);
            if (result) return Ok(result);
            else return BadRequest("Failed to reject staging");
        }


        private async Task<ActionResult<bool>> MoveMemberSettlement(decimal stagingId, string from, string to, string role)
        {
            var user = this.GetUserInfoDto();
            var admin = User.IsInRole("Admin");
            if (string.IsNullOrWhiteSpace(user.BrCode) || (!admin && !User.IsInRole(role))) return Forbid();
            try { return Ok(await _memberDepositPayment.MoveAsync(stagingId, user.BrCode, user.UserId, admin, from, to)); }
            catch (Exception error) when (error is EcsRecoveryException or BusinessDayException) { return BadRequest(error.Message); }
        }

        [HttpGet]
        [Route("GetStagingMasterById/{stagingId:decimal}")]
        public async Task<ActionResult<Staging_Master>> GetStagingMasterById(decimal stagingId)
        {
            var result = await _stagingMasterHandler.GetStagingMasterById(stagingId);
            if (result != null)
            {
                return Ok(result);
            }
            else
            {
                return NotFound();
            }

        }
    }
}
