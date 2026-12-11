using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public interface ITermDepositROITemplateRepository
    {
        Task<bool> AddTermDepositROITemplateAsync(TermDeposit_Roi_Template termDepositROITemplate);
        Task<List<TermDeposit_Roi_Template>> EditTermDepositROITemplateAsync(TermDeposit_Roi_Template termDepositROITemplate);
        Task<bool> IsTermDepositRoiTemplateAssignedAsync(TermDeposit_Roi_Template template);
        Task<List<TDRateOfInterstDto>> GetTermDepositROITemplateListAsync(string[] tdSchemeTypeList);
        Task<double> GetROIForTermDepositAsync(DateTime depositDate, long schemeId, int prdInMonths, int prdInDays,string brCode);
        Task<double> GetPIForRDAsync(DateTime depositDate, long schemeId, int prdInMonths, string brCode);
        Task<List<TermDeposit_Roi_Template>> GetTermDepositRateOfInterestList(string SchemeType, string brCode);
        Task<List<TermDeposit_Roi_Template>> AddTermDepositROITemplateList(List<TermDeposit_Roi_Template> termDepositList);

        Task<double> GetSecurityDepositRoi(long schemeId, DateTime toDate, string brCode);
    }
}
