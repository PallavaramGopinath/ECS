using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Infin8.Coapp.UI.Controllers
{
    /// <summary>
    /// Locker Master page (/locker-master): lockers and locker sizes of the signed-in branch. The branch and user
    /// always come from the claims; a branch code in the request body is ignored.
    /// </summary>
    [Route("api/lockermaster")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class LockerMasterController : ControllerBase
    {
        readonly ILockersHandler _lockersHandler;
        readonly ILockerSizeMasterHandler _lockerSizeMasterHandler;

        public LockerMasterController(ILockersHandler lockersHandler, ILockerSizeMasterHandler lockerSizeMasterHandler)
        {
            _lockersHandler = lockersHandler;
            _lockerSizeMasterHandler = lockerSizeMasterHandler;
        }

        [HttpGet("Data")]
        public async Task<ActionResult<LockerMasterDataDto>> GetData()
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch)) return Forbid();
            try
            {
                return Ok(await _lockersHandler.GetLockerMasterDataAsync(branch));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                return StatusCode(500, new { Message = "Unable to load the locker master. Please try again." });
            }
        }

        [HttpPost("AddLocker")]
        public Task<ActionResult<LockerMasterDataDto>> AddLocker([FromBody] LockerMasterDto locker) =>
            SaveAsync((branch, userId) => _lockersHandler.AddLockerAsync(locker, branch, userId));

        [HttpPost("EditLocker")]
        public Task<ActionResult<LockerMasterDataDto>> EditLocker([FromBody] LockerMasterDto locker) =>
            SaveAsync((branch, _) => _lockersHandler.EditLockerAsync(locker, branch));

        [HttpDelete("DeleteLocker/{id:decimal}")]
        public Task<ActionResult<LockerMasterDataDto>> DeleteLocker(decimal id) =>
            SaveAsync((branch, _) => _lockersHandler.DeleteLockerAsync(id, branch));

        [HttpPost("AddSize")]
        public Task<ActionResult<LockerMasterDataDto>> AddSize([FromBody] LockerSizeDto size) =>
            SaveAsync((branch, userId) => _lockerSizeMasterHandler.AddLockerSizeAsync(size, branch, userId));

        [HttpPost("EditSize")]
        public Task<ActionResult<LockerMasterDataDto>> EditSize([FromBody] LockerSizeDto size) =>
            SaveAsync((branch, _) => _lockerSizeMasterHandler.EditLockerSizeAsync(size, branch));

        /// <summary>Runs one write and returns the refreshed page data, so both tabs stay in step.</summary>
        async Task<ActionResult<LockerMasterDataDto>> SaveAsync(Func<string, decimal, Task> save)
        {
            var user = this.GetUserInfoDto();
            if (string.IsNullOrWhiteSpace(user.BrCode)) return Forbid();
            try
            {
                await save(user.BrCode, user.UserId);
            }
            catch (ArgumentException ex) { return BadRequest(new { Message = ex.Message }); }
            catch (KeyNotFoundException ex) { return NotFound(new { Message = ex.Message }); }
            catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return BadRequest(new { Message = "This locker number already exists in this branch." });
            }
            catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                return BadRequest(new { Message = "This record is in use and cannot be changed this way." });
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                return StatusCode(500, new { Message = "Unable to save. Please try again." });
            }
            return Ok(await _lockersHandler.GetLockerMasterDataAsync(user.BrCode));
        }
    }
}
