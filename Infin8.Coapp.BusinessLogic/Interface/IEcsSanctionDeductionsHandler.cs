using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

/// <summary>Setup of the ledgers offered for manual deduction on ECS Loan Sanction (spec 43 §4).</summary>
public interface IEcsSanctionDeductionsHandler
{
    Task<EcsSanctionDeductionSetupVM> GetSetupAsync(string brCode);
    Task<List<EcsSanctionDeductionVM>> GetActiveAsync(string brCode);
    /// <summary>Adds (Id 0) or changes a deduction. A ledger may appear once per member and once per surety.</summary>
    Task<EcsSanctionDeductionSaveResultVM> SaveAsync(EcsSanctionDeductionVM vm, EcsUserContextVM ctx);
}
