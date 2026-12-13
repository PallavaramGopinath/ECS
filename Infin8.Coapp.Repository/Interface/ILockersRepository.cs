using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public  interface ILockersRepository
    {
        Task<List<LockerMasterDto>> GetLockerMasterListAsync(string brCode);
        Task LockLockersAsync();
        Task<Lockers?> GetLockerAsync(decimal id, string brCode);
        Task<bool> LockerNumberExistsAsync(string brCode, string lockerNumber, decimal excludeId);
        Task<decimal> NextLockerIdAsync(string brCode);
        Task AddLockerAsync(Lockers locker);
        void RemoveLocker(Lockers locker);
        Task<bool> HasActiveAllotmentAsync(decimal lockerId, string brCode);
        Task<bool> HasAnyAllotmentAsync(decimal lockerId, string brCode);
        Task<List<string>> GetPendingAllotmentDataAsync(string brCode);
        Task<List<LockerLookupDto>> GetAvailableLockerList(string brCode);
        Task<bool> UpdateLockerStatusAsAllotted(decimal lockerId, string brCode);
    }
}
