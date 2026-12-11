using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Repository
{
    public interface IReferenceRepository
    {
        Task<List<DropdownItem>> GetReferenceItems(int refType, string brCode, bool factoryRec);

        Task<List<Refer_Data>> GetReferences(string brCode);
        Task LockReferencesAsync();
        Task AddReference(Refer_Data referData);
        Task EditReference(Refer_Data referData);

    }
}
