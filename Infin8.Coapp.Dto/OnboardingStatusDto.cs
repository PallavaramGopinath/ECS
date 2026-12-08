namespace Infin8.Coapp.Dto
{
    /// <summary>Spec 37: the caller's society and whether its onboarding is complete (api/onboarding/Status).</summary>
    public class OnboardingStatusDto
    {
        public string BrCode { get; set; } = string.Empty;
        public string? SocietyName { get; set; }
        public bool IsOnboardingComplete { get; set; } = true;
    }
}
