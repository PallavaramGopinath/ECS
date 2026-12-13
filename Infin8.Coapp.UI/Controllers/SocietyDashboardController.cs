using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.API.Controllers
{
    /// <summary>
    /// Society dashboard (/society-dashboard). Branch, year and business day come from the caller's claims; the
    /// endpoint is gated server-side to ECS societies. Read-only.
    /// </summary>
    [Route("api/societydashboard")]
    [ApiController]
    [Authorize]
    public class SocietyDashboardController : ControllerBase
    {
        readonly ISocietyDashboardHandler _dashboardHandler;
        readonly IGeneralHandler _generalHandler;

        public SocietyDashboardController(ISocietyDashboardHandler dashboardHandler, IGeneralHandler generalHandler)
        {
            _dashboardHandler = dashboardHandler;
            _generalHandler = generalHandler;
        }

        [HttpGet]
        public async Task<ActionResult<SocietyDashboardVM>> Get()
        {
            var u = this.GetUserInfoDto();
            var brCode = u.BrCode ?? "";
            var businessDay = u.CurrentDate == DateTime.MinValue ? DateTime.Today : u.CurrentDate.Date;
            // Financial year starts on 1 April when the claim is missing.
            var yearStart = u.YrBeginningDate == DateTime.MinValue
                ? new DateTime(businessDay.Month >= 4 ? businessDay.Year : businessDay.Year - 1, 4, 1)
                : u.YrBeginningDate.Date;

            Infin8.Coapp.Models.Gen_Bank_Name? society = null;
            try
            {
                if (!string.IsNullOrEmpty(brCode))
                    society = await _generalHandler.GetSocietyData(brCode);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }

            if ((society?.Bank_Type ?? 0).ToInstitutionType() != InstitutionType.ECS)
                return StatusCode(StatusCodes.Status403Forbidden, new SocietyDashboardVM
                {
                    BusinessDay = businessDay,
                    YearStart = yearStart,
                    Error = "The society dashboard is available only to ECS societies."
                });

            try
            {
                var vm = await _dashboardHandler.GetAsync(brCode, u.YrId, yearStart, businessDay);
                vm.SocietyName = society?.Bank_Name?.Trim() ?? "";
                return Ok(vm);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                return StatusCode(StatusCodes.Status500InternalServerError, new SocietyDashboardVM
                {
                    BusinessDay = businessDay,
                    YearStart = yearStart,
                    Error = "The dashboard could not be loaded: " + ex.Message
                });
            }
        }
    }
}
