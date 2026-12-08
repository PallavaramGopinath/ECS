using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.API.Controllers
{
    /// <summary>
    /// ECS society onboarding (spec 37). The onboarding gate in Program.cs lets a society that has not finished onboarding
    /// reach this controller and nothing else under /api. BrCode always comes from the caller's claims.
    /// </summary>
    [Route("api/onboarding")]
    [ApiController]
    [Authorize]
    public class OnboardingController : ControllerBase
    {
        readonly IOnboardingHandler _onboardingHandler;

        public OnboardingController(IOnboardingHandler onboardingHandler)
        {
            _onboardingHandler = onboardingHandler;
        }

        /// <summary>The caller's society name and whether its onboarding is complete (§4).</summary>
        [HttpGet("Status")]
        public async Task<ActionResult<OnboardingStatusDto>> Status()
        {
            var brCode = this.GetUserInfoDto().BrCode;
            if (string.IsNullOrWhiteSpace(brCode)) return Forbid();
            return Ok(await _onboardingHandler.GetStatusAsync(brCode));
        }
    }
}
