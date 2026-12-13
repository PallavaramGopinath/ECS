using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public  interface ILockerStatusMasterHandler
    {
        /// <summary>Active statuses by display order; the table is shared by all branches.</summary>
        Task<List<Locker_Status_Master>> GetLockerStatusesAsync();
    }
}
