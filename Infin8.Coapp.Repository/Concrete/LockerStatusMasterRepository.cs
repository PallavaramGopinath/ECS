using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class LockerStatusMasterRepository : Repository<Locker_Status_Master>, ILockerStatusMasterRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public LockerStatusMasterRepository(DbContext context) : base(context)
        {
        }
        public Task<List<Locker_Status_Master>> GetLockerStatusesAsync() =>
            (from s in CSISContext.Locker_Status_Master
             where s.Is_Active
             orderby s.Display_Order, s.Status_Name
             select s).AsNoTracking().ToListAsync();
    }
}
