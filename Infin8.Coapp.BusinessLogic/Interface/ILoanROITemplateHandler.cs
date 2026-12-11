using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface ILoanROITemplateHandler
    {
        Task<List<Loan_Roi_Template>> GetLoanRateOfInterestListAsync(long schemeId);
        Task<bool> AddLoanROIAsync(Loan_Roi_Template roiTemplate);
        Task<bool> EditLoanROIAsync(Loan_Roi_Template roiTemplate);
        Task<LoanRoiTemplateMaintenanceResult> ModifyLoanTemplateAsync(LoanRoiTemplateChangeRequest request, UserInfoDto user);
        Task<LoanRoiTemplateMaintenanceResult> DeleteLoanTemplateAsync(Loan_Roi_Template original, UserInfoDto user);
        Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef);
        Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef, string brCode);
        Task<List<Loan_Roi_Template>> GetLoanRateOfInterestTemplateList(long schemeId,string brCode);
    }
}
