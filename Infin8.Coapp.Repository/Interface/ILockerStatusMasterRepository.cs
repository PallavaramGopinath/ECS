using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public  interface ILockerStatusMasterRepository
    {
        /// <summary>Active statuses by display order. The table is shared by all branches (it has no BrCode).</summary>
        Task<List<Locker_Status_Master>> GetLockerStatusesAsync();
    }
}
