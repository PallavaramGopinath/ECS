using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository;

public interface IMemCollectionPriorityRepository
{
    Task<List<Mem_CollectionPriority>> GetMemCollectionPriorityAsync(string brCode);
    Task<List<CollectionPriorityOptionVM>> GetOptionsAsync(string brCode);
    Task LockAsync(string brCode);
    Task InsertAsync(List<Mem_CollectionPriority> existing, List<CollectionPriorityRowVM> rows,
        int position, string brCode, decimal userId);
}
