using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository;

public interface IEcsShareCapitalSetupRepository
{
    Task<bool> IsEcsAsync(string brCode);
    Task<string?> GetSocietyNameAsync(string brCode);
    Task<List<EcsShareCapitalSchemeVM>> GetSchemeCatalogAsync(string brCode);
    Task<Ecs_ShareCapital_Setup?> GetSetupAsync(string brCode);
    Task<List<Ecs_ShareCapital_Loan_Schemes>> GetSelectionsAsync(string brCode);
    Task<List<Map_General>> GetMappingsAsync(string brCode);
    Task<string?> GetLedgerNameAsync(decimal ledgerId, string brCode);
    Task<DateTime?> GetBusinessDateAsync(string brCode);
    Task LockForSaveAsync();
    Task LockLoanCalculationAsync(bool includeShareCapitalSetup = true);
    Task<List<EcsShareCapitalLoanVM>> GetPrincipalLoansAsync(decimal memberId, IEnumerable<long> schemeIds, DateTime asOn, string brCode);
    Task<mem_master?> GetOpenMemberAsync(decimal memberId, string brCode);
    Task AddSetupAsync(Ecs_ShareCapital_Setup setup);
    Task AddSelectionsAsync(List<Ecs_ShareCapital_Loan_Schemes> selections);
}
