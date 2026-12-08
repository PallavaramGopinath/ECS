using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// ECS society onboarding (spec 37): the gate flag gen_bank_name.is_onboarding_complete (§4.1), the staging tables
    /// (§15.1) and the template society's masters (§6 pre-fill). Every query is filtered by BrCode. Writes go to the change
    /// tracker except where a method says otherwise; the handler saves.
    /// </summary>
    public interface IOnboardingRepository
    {
        /// <summary>
        /// True unless the society's gen_bank_name row says onboarding is not complete. A blank BrCode, a branch with no
        /// row, a null value and a database where 37-onboarding.sql has not been run all count as complete, so nothing
        /// that works today is gated. Not for use inside a transaction: a missing column would abort it.
        /// </summary>
        Task<bool> IsOnboardingCompleteAsync(string? brCode);

        Task<Onb_Session?> GetSessionAsync(string brCode);
        /// <summary>fin_yr_master.from_date of the branch's year <paramref name="yrId"/>.</summary>
        Task<DateTime?> GetYearStartAsync(string brCode, decimal yrId);
        Task<Onb_Session> AddSessionAsync(string brCode, decimal yrId, DateTime cutover, decimal usrId, DateTime now);
        /// <summary>The current upload of each workbook, without the file bytes.</summary>
        Task<List<Onb_Upload>> GetCurrentUploadsAsync(string brCode, decimal onbId);
        /// <summary>The current upload of one workbook, with the file bytes.</summary>
        Task<Onb_Upload?> GetCurrentUploadFileAsync(string brCode, decimal onbId, string workbook);
        Task<List<Onb_Row>> GetRowsAsync(string brCode, IReadOnlyCollection<decimal> uploadIds);
        /// <summary>Adds the upload and its rows. The previous current upload of the workbook is marked not current and its
        /// staged rows are deleted at once (ExecuteDelete / ExecuteUpdate), so call this inside the handler's transaction.</summary>
        Task<Onb_Upload> AddUploadAsync(Onb_Upload upload, IReadOnlyList<Onb_Row> rows);
        /// <summary>Executes at once.</summary>
        Task SetUploadCountsAsync(string brCode, decimal uploadId, int rows, int errors, int warnings);
        Task<List<Onb_Issue>> GetIssuesAsync(string brCode, decimal onbId);
        /// <summary>Deletes the session's issues at once and adds the new ones to the change tracker.</summary>
        Task ReplaceIssuesAsync(string brCode, decimal onbId, IReadOnlyList<Onb_Issue> issues);
        Task AddAuditAsync(string brCode, decimal onbId, string evt, string? detail, decimal? usrId, DateTime now);
        void SetSessionStatus(Onb_Session session, string status);
        Task<Dictionary<decimal, string>> GetUserNamesAsync(IReadOnlyCollection<decimal> ids);
        Task<OnboardingTemplateMastersVM> GetTemplateMastersAsync(string brCode);
    }
}
