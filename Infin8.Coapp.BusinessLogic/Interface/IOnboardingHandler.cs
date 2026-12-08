using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// ECS society onboarding (spec 37). For now the gate (§4): whether a society has finished onboarding. The workbooks,
    /// checks and commit (§5–§15) come later.
    /// </summary>
    public interface IOnboardingHandler
    {
        /// <summary>
        /// False only when the society's gen_bank_name row says onboarding is not complete. Anything else (no BrCode, no
        /// row, the column not yet added) counts as complete, so no existing society is gated.
        /// </summary>
        Task<bool> IsOnboardingCompleteAsync(string? brCode);

        /// <summary>The society's name and its onboarding flag, for the onboarding page.</summary>
        Task<OnboardingStatusDto> GetStatusAsync(string brCode);
    }
}
