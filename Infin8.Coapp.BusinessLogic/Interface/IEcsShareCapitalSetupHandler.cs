using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public interface IEcsShareCapitalSetupHandler
{
    Task<bool> IsEcsAsync(string brCode);
    Task<EcsShareCapitalSetupVM> GetAsync(string brCode);
    Task<EcsShareCapitalSetupSaveResultVM> SaveAsync(EcsShareCapitalSetupSaveVM request, EcsUserContextVM context);
}
