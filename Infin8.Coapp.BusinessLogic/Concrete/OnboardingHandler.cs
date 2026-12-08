using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>ECS society onboarding (spec 37). See <see cref="IOnboardingHandler"/>.</summary>
    public class OnboardingHandler : IOnboardingHandler
    {
        readonly IUnitOfWork _unitOfWork;

        public OnboardingHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public Task<bool> IsOnboardingCompleteAsync(string? brCode) =>
            _unitOfWork.Onboarding.IsOnboardingCompleteAsync(brCode);

        public async Task<OnboardingStatusDto> GetStatusAsync(string brCode)
        {
            var society = await _unitOfWork.General.GetSocietyData(brCode);
            return new OnboardingStatusDto
            {
                BrCode = brCode,
                SocietyName = string.IsNullOrWhiteSpace(society?.Bank_Name) ? null : society.Bank_Name.Trim(),
                IsOnboardingComplete = await _unitOfWork.Onboarding.IsOnboardingCompleteAsync(brCode)
            };
        }
    }
}
