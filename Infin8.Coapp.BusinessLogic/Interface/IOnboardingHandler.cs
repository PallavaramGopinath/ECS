using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>A refusal meant for the society's user (wrong role, step not ready, onboarding complete …).</summary>
    public class OnboardingException(string message) : Exception(message);

    /// <summary>A file for the browser to save.</summary>
    public sealed record OnboardingFile(byte[] Bytes, string FileName);

    /// <summary>
    /// ECS society onboarding (spec 37): the gate (§4) and, so far, workbooks 1 (Setup) and 2 (Ledger openings): templates,
    /// uploads into the staging tables, validation and the discrepancy report. BrCode, user and year always come from the
    /// caller's claims (<see cref="EcsUserContextVM"/>). Templates and uploads are for the Admin of an ECS society whose
    /// onboarding is not complete; every other user of the society can read.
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

        /// <summary>The session and its steps. Creates the session on the Admin's first visit (C = start of the year).</summary>
        Task<OnboardingSessionDto> GetSessionAsync(EcsUserContextVM ctx);

        /// <summary>The template of a workbook; Setup is pre-filled from <paramref name="templateBrCode"/>'s masters.</summary>
        Task<OnboardingFile> GetTemplateAsync(string workbook, EcsUserContextVM ctx, string? templateBrCode);

        /// <summary>Reads, stages and validates a workbook, then re-validates the whole session.</summary>
        Task<OnboardingUploadResultDto> UploadAsync(string workbook, byte[] file, string fileName, EcsUserContextVM ctx);

        Task<OnboardingIssuePageDto> GetIssuesAsync(EcsUserContextVM ctx, string? workbook, string? sheet, string? severity, int skip, int take);

        /// <summary>The workbook exactly as last uploaded (§14, "Download my upload").</summary>
        Task<OnboardingFile> GetMyUploadAsync(string workbook, EcsUserContextVM ctx);

        /// <summary>The discrepancy report (§14).</summary>
        Task<OnboardingFile> GetReportAsync(EcsUserContextVM ctx);
    }
}
