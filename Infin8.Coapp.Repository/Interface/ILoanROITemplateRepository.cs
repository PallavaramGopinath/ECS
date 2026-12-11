using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public  interface ILoanROITemplateRepository
    {
        Task<List<Loan_Roi_Template>> GetLoanRateOfInterestListAsync(long schemeId);
        Task<bool> AddLoanROIAsync(Loan_Roi_Template roiTemplate);
        Task<bool> EditLoanROIAsync(Loan_Roi_Template roiTemplate);
        Task<Loan_Roi_Template?> GetLoanTemplateForUpdateAsync(decimal roiId, string brCode);
        Task<bool> IsLoanTemplateAssignedAsync(Loan_Roi_Template template);
        Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId,string agency,DateTime wef);
        Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef, string brCode);
        Task<List<Loan_Roi_Template>> GetLoanRateOfInterestTemplateList(long schemeId,string brCode);

    }
}
