using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class DividendController : ControllerBase
    {
        private readonly IMemPayableMasterHandler _memPayableMasterHandler;
        private readonly IMemPayableHandler _memPayableHandler;
        public DividendController(IMemPayableMasterHandler memPayableMasterHandler, IMemPayableHandler memPayableHandler)
        {
            _memPayableMasterHandler = memPayableMasterHandler;
            _memPayableHandler = memPayableHandler;
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("CalculateEcsDividend")]
        public Task<ActionResult<MemberDividendRunVM>> CalculateEcsDividend(DtoDividendCalculation calculation) =>
            RunEcsDividend(calculation, transfer: false);

        [Authorize(Roles = "Admin")]
        [HttpPost("TransferEcsDividend")]
        public Task<ActionResult<MemberDividendRunVM>> TransferEcsDividend(DtoDividendCalculation calculation) =>
            RunEcsDividend(calculation, transfer: true);

        [Authorize(Roles = "Admin")]
        [HttpDelete("PendingEcsDividend/{periodId:decimal}")]
        public async Task<IActionResult> DiscardPendingEcsDividend(decimal periodId)
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch)) return Forbid();
            try
            {
                await _memPayableHandler.DiscardPendingEcsDividendAsync(periodId, branch);
                return NoContent();
            }
            catch (EcsRecoveryException error) { return BadRequest(error.Message); }
        }

        private async Task<ActionResult<MemberDividendRunVM>> RunEcsDividend(DtoDividendCalculation calculation, bool transfer)
        {
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode)) return Forbid();
            try { return Ok(await _memPayableHandler.RunEcsDividendAsync(calculation, user.BrCode, user.UserId, transfer)); }
            catch (EcsRecoveryException error) { return BadRequest(error.Message); }
        }

        [HttpGet]
        [Route("GetLastPayableData/{pbleType:int}/{status}/{brCode}")]
        public async Task<ActionResult<Mem_Payable_Master>> GetLastPayableData(int pbleType, string status, string brCode)
        {
            // An empty master (PbleMaster_Id 0) means no period has been processed yet.
            var result = await _memPayableMasterHandler.GetDividendLastCalculatedData(pbleType, status, brCode);
            return Ok(result ?? new Mem_Payable_Master());
        }

        [HttpGet]
        [Route("GetPbleMasterData/{pbleType:int}/{status}/{brCode}")]
        public async Task<ActionResult<List<Mem_Payable_Master>>> GetPbleMasterDataList(int pbleType, string status, string brCode)
        {
            List<Mem_Payable_Master> masterList = new();
            var result = await _memPayableMasterHandler.GetCalculatedDataList(pbleType, status, brCode);
            if(result != null && result.Any())
            {
                masterList = result.ToList();
            }
            return Ok(masterList);
        }
    }
}
