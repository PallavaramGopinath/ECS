using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;

namespace Infin8.Coapp.API.Controllers
{
    [Route("api/loan")]
    [ApiController]
    //[Authorize]
    public class LoanController : ControllerBase
    {
        readonly ILoanSchemeHandler _loanSchemeHandler;
        readonly ILoanSchemeGroupHandler _loanSchemeGroupHandler;
        readonly ILoanTrnHandler _loanTrnHandler;
        readonly IJLDetailsHandler _jlDetailsHandler;
        readonly IJLEligibleHandler _jleligibleHandler;
        readonly IJLMaximimumLimitHandler _jlelMaximimumLimitHandler;
        readonly ILoanROITemplateHandler _loanROITemplateHandler;

        public LoanController(ILoanSchemeHandler loanSchemeHandler, ILoanTrnHandler loanTrnHandler,
            IJLDetailsHandler jLDetailsHandler, IJLEligibleHandler jLEligibleHandler,
            IJLMaximimumLimitHandler jLMaximimumLimitHandler, ILoanROITemplateHandler loanROITemplateHandler,
            ILoanSchemeGroupHandler loanSchemeGroupHandler)
        {
            _loanSchemeHandler = loanSchemeHandler;
            _loanTrnHandler = loanTrnHandler;
            _jlDetailsHandler = jLDetailsHandler;
            _jleligibleHandler = jLEligibleHandler;
            _jlelMaximimumLimitHandler = jLMaximimumLimitHandler;
            _loanROITemplateHandler = loanROITemplateHandler;
            _loanSchemeGroupHandler = loanSchemeGroupHandler;
        }
        //[Authorize(Roles = $"{RoleConstants.Admin},{RoleConstants.Maker},{RoleConstants.Checker},{RoleConstants.Configurator}")] // to authorize two roles, use $"{RoleConstants.Admin},{RoleConstants.Maker}"
        //[Authorize(Roles = RoleConstants.Configurator)]
        [HttpPost]
        [Route("AddLoanScheme")]
        public async Task<ActionResult<Loan_Schemes>> AddScheme([FromBody]  Loan_Schemes loanscheme)
        {
            var result = await _loanSchemeHandler.AddLoanSchemeAsync(loanscheme);
            if (result) return Ok(result);
            else return NotFound();
        }

        [HttpPost("SaveLoanScheme")]
        public async Task<ActionResult> SaveLoanScheme([FromBody] LoanSchemeSaveRequest request)
        {
            if (request.LoanScheme.Scheme_Id != 0) return BadRequest("A new loan scheme must not have an ID.");
            await _loanSchemeHandler.SaveLoanSchemeAsync(request, false);
            return Ok();
        }

        [HttpPut("SaveLoanScheme/{schemeId:long}")]
        public async Task<ActionResult> UpdateLoanScheme(long schemeId, [FromBody] LoanSchemeSaveRequest request)
        {
            if (schemeId <= 0 || request.LoanScheme.Scheme_Id != schemeId) return BadRequest("Loan scheme ID does not match.");
            await _loanSchemeHandler.SaveLoanSchemeAsync(request, true);
            return Ok();
        }

        [HttpGet("DeductableSchemes/{schemeId:long}/{brCode}")]
        public async Task<ActionResult<List<long>>> GetDeductableSchemes(long schemeId, string brCode) =>
            Ok(await _loanSchemeHandler.GetDeductableSchemeIdsAsync(schemeId, brCode));

        #region Loan Scheme
        [HttpGet]
        [Route("GetLoanSchemes/{loanType:int}/{brCode}")]
        public async Task<ActionResult<List<DropdownItem>>> GetLoanSchemeItems(int loanType, string brCode)
        {
            List<DropdownItem> items = new List<DropdownItem>();
            items = await _loanSchemeHandler.GetLoanSchemeItemsAsync(loanType, brCode);
            if (items.Count > 0) return Ok(items);
            else
                return NotFound();
        }

        [HttpGet]
        [Route("GetLoanScheme/{scheme_id:long}/{brCode}")]
        public async Task<ActionResult<Loan_Schemes>> GetLoanScheme(long scheme_id, string brCode)
        {
            Loan_Schemes scheme = new Loan_Schemes();
            try
            {
                scheme = await _loanSchemeHandler.GetLoanSchemesAsync(scheme_id, brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return scheme;
        }

        [HttpGet]
        [Route("GetLoanSchemeList/{loanType:int}/{brCode}")]
        public async Task<ActionResult<List<Loan_Schemes>>> GetLoanSchemeList(int loanType, string brCode)
        {
            List<Loan_Schemes> schemeList = new List<Loan_Schemes>();
            try
            {
                var result = await _loanSchemeHandler.GetLoanSchemeListByType(loanType, brCode);
                if (result != null && result.Any())
                {
                    schemeList = result.ToList();
                    return Ok(schemeList);
                }
                else
                {
                    return NotFound();
                }
            }
            catch (Exception)
            {
                return NotFound();
            }
        }

        [HttpGet]
        [Route("GetAllLoanProducts/{brCode}")]
        public async Task<ActionResult<List<Loan_Schemes>>> GetAllLoanProducts(string brCode)
        {
            List<Loan_Schemes> items = new List<Loan_Schemes>();
            items = await _loanSchemeHandler.GetAllLoanProductes(brCode);
            if (items.Count > 0) return Ok(items);
            else
                return NotFound();
        }
        #endregion

        #region Loan Scheme Group
        [HttpGet]
        [Route("GetLoanSchemeGroupList")]
        public async Task<ActionResult<List<Loan_Schemes_Group>>> GetLoanSchemeGroupList()
        {
            List<Loan_Schemes_Group> schemeList = new List<Loan_Schemes_Group>();
            schemeList = await _loanSchemeGroupHandler.GetLoanSchemesGroup();
            if (schemeList != null && schemeList.Any())
            {
                return Ok(schemeList);
            }
            else
                return NotFound();
        }
        #endregion 

        #region Jewel Loan
        [HttpGet]
        [Route("GetJLNosByMemId/{memId:decimal}/{loantype:int}/{brCode}")]
        public async Task<ActionResult<List<DropdownItem>>> GetJewelLoanNosByMemId(decimal memId, int loanType, string brCode)
        {
            List<DropdownItem> loanNoList = new List<DropdownItem>();
            var result = await _loanTrnHandler.GetLoanNosAsync(memId, loanType, brCode);
            if (result.Count > 0) loanNoList = result.ToList();
            return Ok(loanNoList);
        }
        [HttpGet]
        [Route("GetJLBalance")]
        public async Task<ActionResult<List<JewelLoanBalance>>> GetJewelLoanBalance([FromQuery] decimal[] loanIdList, [FromQuery] DateTime endDate, [FromQuery] string brCode)
        {
            List<JewelLoanBalance>? jlBalanceList = new List<JewelLoanBalance>();
            var result = await _loanTrnHandler.GetJewelLoanNoBalanceAsync(loanIdList, endDate, brCode);
            if (result != null && result.Count > 0)
            {
                jlBalanceList = result.ToList();
                return Ok(jlBalanceList);
            }
            else
            {
                return NotFound();
            }

        }

        [HttpGet]
        [Route("GetMarketRate/{brCode}")]
        public async Task<ActionResult<JewelLoanMarketRate>> GetJewelLoanMarketRate(string brCode)
        {
            try
            {
                var rate = await _jlDetailsHandler.GetMarketRateAndAdoptedRateAsync(brCode);
                return Ok(rate);
            }
            catch (Exception)
            {
                return NotFound();
            }
        }

        [HttpGet]
        [Route("GetJLEligiblePercentage/{brCode}")]
        public async Task<ActionResult<double>> GetJewelLoanEligiblePercentage(string brCode)
        {
            double eligiblePercentage = 0;
            try
            {
                eligiblePercentage = await _jleligibleHandler.GetJLEligiblePercentageAsync(brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(eligiblePercentage);
        }

        [HttpGet]
        [Route("GetJLMaximumLimit")]
        public async Task<ActionResult<double>> GetJewelLoanMaximumLimit([FromQuery] DateTime wef, [FromQuery] string brCode)
        {
            double maxLimit = 0;
            try
            {
                maxLimit = await _jlelMaximimumLimitHandler.GetJLMaximumLimitAsync(wef, brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(maxLimit);
        }


        [HttpGet]
        [Route("GetJLPeriod/{schemeId:int}/{brCode}")]
        public async Task<ActionResult<int>> GetJewelLoanPeriodOfLoan(long schemeId, string brCode)
        {
            int period = 0;
            try
            {
                period = await _loanSchemeHandler.GetPeriodOfLoan(schemeId, brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(period);
        }

        [HttpGet]
        [Route("GetJLExistingLoanOutstandingByMemId/{memId:decimal}/{brCode}")]
        public async Task<ActionResult<double>> GetJewelLoanExistingBalanceByMemId(decimal memId, string brCode)
        {
            double loanBalance = 0;
            try
            {
                loanBalance = await _loanTrnHandler.GetJLExistingLoanOutstandingAsync(memId, brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(loanBalance);
        }
        #endregion

        #region Rate of Interest
        [HttpGet]
        [Route("GetRateOfInterest")]
        public async Task<ActionResult<LoanROIAndPIVM>> GetLoanRateOfInterest([FromQuery] long schemeId, [FromQuery] string agency, [FromQuery] DateTime wef, [FromQuery] string brCode)
        {
            LoanROIAndPIVM roi = new LoanROIAndPIVM();
            try
            {
                var roitmp = await _loanROITemplateHandler.GetLoanROIAndPIFromTemplateAsync(schemeId, agency, wef, brCode);
                if (roitmp != null)
                {
                    roi = roitmp;
                }
                else
                {
                    roi.Roi = 0;
                    roi.Pi = 0;
                }
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(roi);
        }

        [HttpGet]
        [Route("GetRateOfInterest/{schemeId:int}/{agency}/{wef}/{brCode}")]
        public async Task<ActionResult<LoanROIAndPIVM>> GetLoanRateOfInterest(long schemeId, string agency, string wef, string brCode)
        {
            LoanROIAndPIVM roi = new LoanROIAndPIVM();
            try
            {
                DateTime.TryParse(wef, out DateTime wefFormated);
                roi = await _loanROITemplateHandler.GetLoanROIAndPIFromTemplateAsync(schemeId, agency, wefFormated, brCode);
            }
            catch (Exception)
            {
                return NotFound();
            }
            return Ok(roi);
        }

        [HttpGet]
        [Route("GetLoanRateOfInterestList/{schemeId:int}/{brCode}")]
        public async Task<ActionResult<List<Loan_Roi_Template>>> GetLoanRateOfInterestTemplateList(long schemeId, string brCode)
        {
            List<Loan_Roi_Template> roiList = new();
            var query = await  _loanROITemplateHandler.GetLoanRateOfInterestTemplateList(schemeId, brCode);
            if (query != null && query.Count > 0) roiList = query.ToList();
            return Ok(roiList);
        }

        [HttpPost]
        [Route("AddRateOfInterest")]
        public async Task<ActionResult<List<Loan_Roi_Template>>> AddRateOfInterest([FromBody] Loan_Roi_Template roiTemplate)
        {
            List<Loan_Roi_Template > roiList = new();
            var result = await _loanROITemplateHandler.AddLoanROIAsync(roiTemplate);
            if(result == true)
            {
                roiList = await _loanROITemplateHandler.GetLoanRateOfInterestTemplateList(roiTemplate.Scheme_Id, roiTemplate.BrCode!);
            }
            return Ok(roiList .ToArray());
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("RateOfInterest/{roiId:decimal}")]
        public async Task<ActionResult<LoanRoiTemplateMaintenanceResult>> ModifyRateOfInterest(
            decimal roiId, [FromBody] LoanRoiTemplateChangeRequest request)
        {
            if (request.Original == null || request.Updated == null || roiId != request.Original.Roi_Id)
                return BadRequest(new LoanRoiTemplateMaintenanceResult { Message = "Loan interest template ID does not match." });
            var result = await _loanROITemplateHandler.ModifyLoanTemplateAsync(request, this.GetUserInfoDto());
            return result.Success ? Ok(result) : Conflict(result);
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("DeleteRateOfInterest/{roiId:decimal}")]
        public async Task<ActionResult<LoanRoiTemplateMaintenanceResult>> DeleteRateOfInterest(
            decimal roiId, [FromBody] Loan_Roi_Template original)
        {
            if (roiId != original.Roi_Id)
                return BadRequest(new LoanRoiTemplateMaintenanceResult { Message = "Loan interest template ID does not match." });
            var result = await _loanROITemplateHandler.DeleteLoanTemplateAsync(original, this.GetUserInfoDto());
            return result.Success ? Ok(result) : Conflict(result);
        }

        #endregion

        #region Term Deposit Loans
        [HttpGet]
        [Route("GetLoanOnTD")]
        public async Task<ActionResult<List<LoanDetailsVM>>> GetTDLoanDetailsByTDIdsAsync([FromQuery] decimal[] TDNos, [FromQuery] DateTime toDate, [FromQuery] string brCode)
        {
            List<LoanDetailsVM> loanDetails = new List<LoanDetailsVM>();
            try
            {
                loanDetails = await _loanTrnHandler.GetTDLoanDetailsByTDIdsAsync(TDNos, toDate, brCode);
                return Ok(loanDetails);
            }
            catch (Exception)
            {
                return NotFound();
            }
        }

        [HttpGet]
        [Route("GetTDLoanBalance")]
        public async Task<ActionResult<List<TDLoanData>>> GetTDLoanBalance([FromQuery] decimal[] tdIds, [FromQuery] string brCode)
        {
            List<TDLoanData> loanList = new List<TDLoanData>();
            try
            {
                loanList = await _loanTrnHandler.GetTDLoanDetailsByTDIds(tdIds, brCode);
                return Ok(loanList);
            }
            catch (Exception)
            {
                return NotFound();
            }
        }

        [HttpGet]
        [Route("GetTDLoanData")] ///this is final
        public async Task<ActionResult<List<DtoTermDepositLoan>>> GetTDLoanData([FromQuery] List<decimal> tdIds, [FromQuery] DateTime toDate, [FromQuery] string brCode)
        {
            List<DtoTermDepositLoan> loanList = new List<DtoTermDepositLoan>();
            try
            {
                loanList = await _loanTrnHandler.GetTDLoanDataByTDIds(tdIds, toDate, brCode);
                return Ok(loanList);
            }
            catch (Exception)
            {
                return NotFound();
            }
        }
        [HttpGet]
        [Route("GetTDLoanBalanceByLoanId")]
        public async Task<ActionResult<List<DtoTermDepositLoanBalance>>> GetFDLoanBalanceByLoanId([FromQuery] List<decimal> loanIdList, [FromQuery] DateTime toDate, [FromQuery] string brCode)
        {
            List<DtoTermDepositLoanBalance> LoanList = new List<DtoTermDepositLoanBalance>();
            try
            {
                LoanList = await _loanTrnHandler.GetTDLoanBalanceByTDIds(loanIdList, toDate, brCode);
                return Ok(LoanList);
            }
            catch (Exception)
            {
                return NotFound();
            }
        }
        #endregion

        #region Salary Loan
        [HttpGet]
        [Route("GetPayLoanBalance/{empId:decimal}/{loanType:int}/{toDate}/{brCode}")]
        public async Task<ActionResult<List<PayLoanBalanceVM>>> GetPayLoanBalance(decimal empId, int loanType, string toDate, string brCode)
        {
            List<PayLoanBalanceVM> loanBalance = new List<PayLoanBalanceVM>();
            try
            {
                DateTime.TryParse(toDate, out DateTime toDateFormated);
                var result = await _loanTrnHandler.GetPayLoanBalance(empId, loanType, toDateFormated, brCode);
                if (result != null && result.Any())
                {
                    loanBalance = result.ToList();
                    return Ok(loanBalance);
                }
                else
                {
                    return NotFound();
                }
            }
            catch (Exception)
            {
                return NotFound();
                //Console.Write(ex.Message);
            }
        }

        [HttpGet]
        [Route("GetPayLoanBalance")]
        public async Task<ActionResult<List<PayLoanBalanceVM>>> GetPayLoanBalance([FromQuery] decimal[] loanIdList, [FromQuery] DateTime endDate, [FromQuery] string brCode)
        {
            List<PayLoanBalanceVM>? jlBalanceList = new List<PayLoanBalanceVM>();
            var result = await _loanTrnHandler.GetPayLoanBalance(loanIdList, endDate, brCode);
            if (result != null && result.Count > 0)
            {
                jlBalanceList = result.ToList();
                return Ok(jlBalanceList);
            }
            else
            {
                return NotFound();
            }

        }

        [HttpGet]
        [Route("GetStaffLoanDisbursementData/{vocId:decimal}/{brCode}")]
        public async Task<ActionResult<DtoLoanDisbursementStaff>> GetStaffLoanDisbursementData(decimal vocId, string brCode)
        {
            DtoLoanDisbursementStaff staffLoan = new();
            var result = await _loanTrnHandler.GetStaffLoanDisbursement(vocId, brCode);
            if (result != null && result.Scheme_Id > 0)
            {
                staffLoan = result;
                //return Ok(staffLoan);
            }
            else
            {
                //return NotFound();
            }
            return Ok(staffLoan);
        }
        #endregion
    }
}

