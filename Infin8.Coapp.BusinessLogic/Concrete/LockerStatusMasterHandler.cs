using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public  class LockerStatusMasterHandler : ILockerStatusMasterHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public LockerStatusMasterHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public Task<List<Locker_Status_Master>> GetLockerStatusesAsync() =>
            _unitOfWork.LockerStatusMaster.GetLockerStatusesAsync();
    }
}
