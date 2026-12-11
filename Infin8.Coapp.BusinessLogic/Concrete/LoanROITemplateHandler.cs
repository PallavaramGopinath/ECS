using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class LoanROITemplateHandler : ILoanROITemplateHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public LoanROITemplateHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<bool> AddLoanROIAsync(Loan_Roi_Template roiTemplate)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.LoanROITemplate.AddLoanROIAsync(roiTemplate);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Loan rate of interest template not saved");
            }
            return result;
        }

        public async Task<bool> EditLoanROIAsync(Loan_Roi_Template roiTemplate)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.LoanROITemplate.EditLoanROIAsync(roiTemplate);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Loan rate of interst template not deleted");
            }
            return result;
        }

        public  async Task<List<Loan_Roi_Template>> GetLoanRateOfInterestListAsync(long schemeId)
        {
            return await  _unitOfWork.LoanROITemplate.GetLoanRateOfInterestListAsync(schemeId);
        }
       
        public async Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef)
        {
            return await _unitOfWork.LoanROITemplate.GetLoanROIAndPIFromTemplateAsync(schemeId, agency, wef);
        }

        public async Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef, string brCode)
        {
            return  await _unitOfWork.LoanROITemplate.GetLoanROIAndPIFromTemplateAsync(schemeId, agency,wef,brCode);
        }

        public async Task<List<Loan_Roi_Template>> GetLoanRateOfInterestTemplateList(long schemeId,string brCode)
        {
            return await _unitOfWork.LoanROITemplate.GetLoanRateOfInterestTemplateList(schemeId,brCode);
        }

        public Task<LoanRoiTemplateMaintenanceResult> ModifyLoanTemplateAsync(LoanRoiTemplateChangeRequest request, UserInfoDto user) =>
            ChangeLoanTemplateAsync(request.Original, request.Updated, user);

        public Task<LoanRoiTemplateMaintenanceResult> DeleteLoanTemplateAsync(Loan_Roi_Template original, UserInfoDto user) =>
            ChangeLoanTemplateAsync(original, null, user);

        private async Task<LoanRoiTemplateMaintenanceResult> ChangeLoanTemplateAsync(
            Loan_Roi_Template original, Loan_Roi_Template? updated, UserInfoDto user)
        {
            LoanRoiTemplateMaintenanceResult Failed(string message) => new() { Message = message };
            if (string.IsNullOrWhiteSpace(user.BrCode) || original.Roi_Id <= 0)
                return Failed("Loan interest template not found.");

            _unitOfWork.BeginTransaction();
            try
            {
                var repo = _unitOfWork.LoanROITemplate;
                var current = await repo.GetLoanTemplateForUpdateAsync(original.Roi_Id, user.BrCode);
                if (current == null)
                {
                    _unitOfWork.RollBack();
                    return Failed("Loan interest template not found. Reload the list.");
                }
                if (current.Scheme_Id != original.Scheme_Id || current.Wef != original.Wef
                    || current.Roi != original.Roi || current.Pi != original.Pi)
                {
                    _unitOfWork.RollBack();
                    return Failed("This template has changed. Reload the list before trying again.");
                }
                if (await repo.IsLoanTemplateAssignedAsync(current))
                {
                    _unitOfWork.RollBack();
                    return Failed(updated == null
                        ? "This interest template is assigned to a loan and cannot be deleted."
                        : "This interest template is assigned to a loan and cannot be modified. Create a new template instead.");
                }
                if (updated == null)
                {
                    current.RoiTemplate_Delete = true;
                }
                else
                {
                    if (updated.Roi_Id != current.Roi_Id || updated.Scheme_Id != current.Scheme_Id
                        || updated.Wef == default || !double.IsFinite(updated.Roi) || updated.Roi < 0
                        || !double.IsFinite(updated.Pi) || updated.Pi < 0)
                    {
                        _unitOfWork.RollBack();
                        return Failed("Enter an effective date and valid, non-negative rates for the same loan product.");
                    }
                    // Moving an unused template earlier must not rewrite an existing loan's window.
                    var proposed = new Loan_Roi_Template
                    {
                        Scheme_Id = current.Scheme_Id, Agency = current.Agency,
                        BrCode = current.BrCode, Wef = updated.Wef.Date, Roi = updated.Roi, Pi = updated.Pi
                    };
                    if (updated.Wef.Date != current.Wef.Date && await repo.IsLoanTemplateAssignedAsync(proposed))
                    {
                        _unitOfWork.RollBack();
                        return Failed("The new effective date covers an existing loan. Create a new template instead.");
                    }
                    current.Wef = updated.Wef.Date;
                    current.Roi = updated.Roi;
                    current.Pi = updated.Pi;
                }
                current.Usr_Id = user.UserId;
                current.Yr_Id = user.YrId;
                current.Updt = true;
                await _unitOfWork.CompleteAsync();
                var templates = await repo.GetLoanRateOfInterestTemplateList(0, user.BrCode);
                _unitOfWork.CommitTransaction();
                return new LoanRoiTemplateMaintenanceResult
                {
                    Success = true,
                    Message = updated == null ? "Loan interest template deleted successfully." : "Loan interest template modified successfully.",
                    Templates = templates
                };
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }

    }
}
