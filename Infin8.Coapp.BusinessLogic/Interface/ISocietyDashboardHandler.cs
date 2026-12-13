using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>Builds the society dashboard (/society-dashboard) from live ECS data. Read-only.</summary>
    public interface ISocietyDashboardHandler
    {
        /// <summary>All dashboard figures for the branch as on the business day; the year runs from <paramref name="yearStart"/>.</summary>
        Task<SocietyDashboardVM> GetAsync(string brCode, decimal yrId, DateTime yearStart, DateTime businessDay);
    }
}
