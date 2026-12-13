using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public  interface ILockersHandler
    {
        Task<List<LockerLookupDto>> GetAvailableLockerList(string brCode);
        Task<bool> UpdateLockerStatusAsAllotted(decimal lockerId, string brCode);

        #region Locker Master
        /// <summary>Lockers, sizes and statuses of the branch for the Locker Master page.</summary>
        Task<LockerMasterDataDto> GetLockerMasterDataAsync(string brCode);
        Task AddLockerAsync(LockerMasterDto locker, string brCode, decimal userId);
        Task EditLockerAsync(LockerMasterDto locker, string brCode);
        Task DeleteLockerAsync(decimal lockerId, string brCode);
        #endregion
    }
}
