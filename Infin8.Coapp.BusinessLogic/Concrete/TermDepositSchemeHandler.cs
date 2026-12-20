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
    public class TermDepositSchemeHandler : ITermDepositSchemeHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public TermDepositSchemeHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        private async Task ValidateAsync(TermDeposit_Schemes scheme)
        {
            if (scheme.BrCode is string branch && scheme.TDSchemeType is "F" or "C" or "R" &&
                (await _unitOfWork.General.GetSocietyData(branch))?.Bank_Type == 3)
            {
                var ledgers = await _unitOfWork.DepositInterest.LedgersAsync(branch);
                if (!ledgers.Contains(scheme.Led_Id) || !ledgers.Contains(scheme.IntLed_Id))
                    throw new InvalidOperationException("Choose active principal and interest ledgers in this branch.");
            }
        }

        public async Task<List<TermDeposit_Schemes>> AddTermDepositSchemeAsync(TermDeposit_Schemes termDepositScheme)
        {
            List<TermDeposit_Schemes> schemes = new();
            try
            {
                await ValidateAsync(termDepositScheme);
                var result = await _unitOfWork.TermDepositScheme.AddTermDepositSchemeAsync(termDepositScheme);
                await _unitOfWork.CompleteAsync();
                if (result != null && result.Count > 0) schemes = result.ToList();
            }
            catch (Exception ex)
            {
                schemes = new();
                throw new InvalidOperationException(ex.Message + " Something went wrong! Term deposit scheme not saved");
            }
            return schemes;
        }

        public async Task<List<TermDeposit_Schemes>> EditTermDepositSchemeAsync(TermDeposit_Schemes termDepositScheme)
        {
            List<TermDeposit_Schemes> schemes = new();
            try
            {
                await ValidateAsync(termDepositScheme);
                var result = await _unitOfWork.TermDepositScheme.EditTermDepositSchemeAsync(termDepositScheme);
                await _unitOfWork.CompleteAsync();
                if (result != null && result.Count > 0) schemes = result.ToList();
            }
            catch (Exception ex)
            {
                schemes = new();
                throw new InvalidOperationException(ex.Message + " Something went wrong! Term deposit scheme not deleted");
            }
            return schemes;
        }

        public async Task<TermDeposit_Schemes> GetTermDepositSchemeByIdAsync(long schemeId)
        {
            return await _unitOfWork.TermDepositScheme.GetTermDepositSchemeByIdAsync(schemeId);
        }

        public async Task<List<TermDeposit_Schemes>> GetTermDepositSchemeListAsync(string brCode)
        {
            return await _unitOfWork.TermDepositScheme.GetTermDepositSchemeListAsync(brCode);
        }

        public async Task<List<DropdownItem>> GetTermDepositSchemeListBySchemeTypeArrayAsync(string[] schemeTypes, string brCode)
        {
            return await _unitOfWork.TermDepositScheme.GetTermDepositSchemeListBySchemeTypeArrayAsync(schemeTypes,brCode);
        }

        public async Task<List<DropdownItem>> GetTermDepositSchemeTypesAsync()
        {
            return await _unitOfWork.TermDepositScheme.GetTermDepositSchemeTypesAsync();
        }
    }
}
