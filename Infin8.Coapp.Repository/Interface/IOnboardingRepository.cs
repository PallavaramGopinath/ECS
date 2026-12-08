namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// ECS society onboarding (spec 37). For now only the gate flag, gen_bank_name.is_onboarding_complete (§4.1).
    /// </summary>
    public interface IOnboardingRepository
    {
        /// <summary>
        /// True unless the society's gen_bank_name row says onboarding is not complete. A blank BrCode, a branch with no
        /// row, a null value and a database where 37-onboarding.sql has not been run all count as complete, so nothing
        /// that works today is gated. Not for use inside a transaction: a missing column would abort it.
        /// </summary>
        Task<bool> IsOnboardingCompleteAsync(string? brCode);
    }
}
