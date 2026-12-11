using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public interface IMemCollectionPriorityHandler
{
    Task<CollectionPriorityStateVM> GetStateAsync(string brCode);
    Task AddAsync(AddCollectionPriorityVM request, string brCode, decimal userId);
}
