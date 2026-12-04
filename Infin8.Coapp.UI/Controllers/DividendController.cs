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
        private IMemPayableMasterHandler _memPayableMasterHandler;
        public DividendController( IMemPayableMasterHandler memPayableMasterHandler )
        {
            _memPayableMasterHandler = memPayableMasterHandler;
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
