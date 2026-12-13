using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public  interface ILockerSizeMasterRepository
    {
        Task<List<LockerSizeDto>> GetLockerSizesAsync(string brCode);
        Task<Locker_Size_Master?> GetLockerSizeAsync(decimal id, string brCode);
        Task LockSizesAsync();
        Task<bool> SizeNameExistsAsync(string brCode, string sizeName, decimal excludeId);
        Task<decimal> NextSizeIdAsync(string brCode);
        Task<int> NextDisplayOrderAsync(string brCode);
        Task AddLockerSizeAsync(Locker_Size_Master size);
    }
}
