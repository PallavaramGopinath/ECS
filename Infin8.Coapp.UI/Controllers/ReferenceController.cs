using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.AspNetCore.Mvc;
using System.Net;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Authorization;
namespace API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ReferenceController : ControllerBase
    {
        readonly IReferenceHandler _referenceHandler;
        readonly IAreaMasterHandler _areaMasterHandler;
        readonly IBankMasterHandler _bankMasterHandler;
        readonly IReferenceConstituencyHandler _referenceConstituencyHandler;
        //readonly IDistrictMasterHandler _districtHandler;
        /// <summary>
        /// , IDistrictMasterHandler districtHandler
        /// </summary>
        /// <param name="referenceHandler"></param>

        public ReferenceController(IReferenceHandler referenceHandler, IAreaMasterHandler areaMasterHandler, 
            IBankMasterHandler bankMasterHandler, IReferenceConstituencyHandler referenceConstituencyHandler)
        {
            _referenceHandler = referenceHandler;
            _areaMasterHandler = areaMasterHandler;
            _bankMasterHandler = bankMasterHandler;
            _referenceConstituencyHandler = referenceConstituencyHandler;
            //_districtHandler = districtHandler;
        }
        [HttpGet]
        [Route ("{refType:int}/{brCode}/{factoryRec:bool}")]
        public async Task<ActionResult<List<DropdownItem>>> GetReferenceItems(int refType, string brCode, bool factoryRec) 
        {
            List<DropdownItem> items = new List<DropdownItem>();
            items = await _referenceHandler.GetReferenceItems(refType, brCode, factoryRec);
            return Ok(items);
        }

        //[HttpGet]
        //[Route ("District")]
        //public ActionResult<List<DropdownItem>> GetDistrictItems()
        //{
        //    List<DropdownItem> items = new List<DropdownItem>();

        //    items = _districtHandler.GetDistrictItems();
        //    if (items.Count > 0) return Ok(items);
        //    else return NotFound();
        //}

        [HttpGet]
        [Route("Area/{brCode}")]
        public async Task<ActionResult<List<DropdownItem>>> GetAreaItems(string brCode)
        {
            List<DropdownItem> items = new List<DropdownItem>();
            items =  await _areaMasterHandler.GetAreaItems(brCode);
            if (items.Count > 0) return Ok(items);
            else return NotFound();
        }

        [HttpGet]
        [Route ("BankItems")]
        public async Task<ActionResult<List<DropdownItem>>> GetBankItems()
        {
            List<DropdownItem> items = new List<DropdownItem>();
            items = await  _bankMasterHandler.GetBankItemsAsync();
            if (items.Count > 0) return Ok(items);
            else return NotFound();
        }

        [HttpGet]
        [Route("Constituencies")]
        public async Task<ActionResult<List<DropdownItem>>> GetConstituencis()
        {
            List<DropdownItem> items = new List<DropdownItem>();
            items = await _referenceConstituencyHandler.GetConstituencyItems();
            if(items.Count > 0) return Ok(items.ToList());
            else return NotFound();
        }

        #region Reference Data
        [Authorize(Roles = "Admin")]
        [HttpGet("GetReferenceData/{brCode}")]
        public async Task<ActionResult<List<Refer_Data>>> GetReferenceData(string brCode)
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch) || branch != brCode) return Forbid();
            return Ok(await _referenceHandler.GetReferences(branch));
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("AddReferenceData")]
        public Task<ActionResult<List<Refer_Data>>> AddReferenceData([FromBody] Refer_Data referData) =>
            SaveReferenceData(referData, true);

        [Authorize(Roles = "Admin")]
        [HttpPost("EditReferenceData")]
        public Task<ActionResult<List<Refer_Data>>> EditReferenceData([FromBody] Refer_Data referData) =>
            SaveReferenceData(referData, false);

        private async Task<ActionResult<List<Refer_Data>>> SaveReferenceData(Refer_Data data, bool create)
        {
            var branch = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(branch)) return Forbid();
            data.BrCode = branch;
            try
            {
                return Ok(create ? await _referenceHandler.AddReference(data) : await _referenceHandler.EditReference(data));
            }
            catch (ArgumentException ex) { return BadRequest(new { Message = ex.Message }); }
            catch (KeyNotFoundException ex) { return NotFound(new { Message = ex.Message }); }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                return StatusCode(500, new { Message = "Unable to save the reference. Please try again." });
            }
        }
        #endregion

        #region Reference Area
        [HttpGet]
        [Route("GetReferenceArea/{brCode}")]
        public async Task<ActionResult<List<Refer_Area>>> GetReferenceArea(string brCode)
        {
            List<Refer_Area> items = new();
            var response = await _areaMasterHandler.GetAreas(brCode);
            if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }

        [HttpGet]
        [Route("GetReferenceAreaWithTalukDistrict/{brCode}")]
        public async Task<ActionResult<List<DtoReferArea>>> GetReferenceAreaWithTalukDistrict(string brCode)
        {
            List<DtoReferArea> items = new();
            var response = await _areaMasterHandler.GetAreasWithTalukDistrictNames(brCode);
            if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }

        [HttpPost]
        [Route("AddReferenceArea")]
        public async Task<ActionResult<List<Refer_Area>>> AddReferenceArea([FromBody] Refer_Area referArea)
        {
            List<Refer_Area> items = new();
            var response = await _areaMasterHandler.AddArea(referArea);
             if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }

        [HttpPost]
        [Route("EditReferenceArea")]
        public async Task<ActionResult<List<Refer_Data>>> EditReferenceArea([FromBody] Refer_Area referArea)
        {
            List<Refer_Area> items = new();
            var response = await _areaMasterHandler.EditArea (referArea);
            if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }

        [HttpGet]
        [Route("GetTaluks/{brCode}")]
        public async Task<ActionResult<List<Refer_Taluk>>> GetTaluks(string brCode)
        {
            List<Refer_Taluk> items = new();
            var response = await _areaMasterHandler.GetTaluks(brCode);
            if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }
        [HttpGet]
        [Route("GetDistricts/{brCode}")]
        public async Task<ActionResult<List<Refer_District>>> GetDistricts(string brCode)
        {
            List<Refer_District> items = new();
            var response = await _areaMasterHandler.GetDistricts(brCode);
            if (response != null && response.Count > 0) items = response.ToList();
            return Ok(items);
        }
        #endregion 
    }
}
