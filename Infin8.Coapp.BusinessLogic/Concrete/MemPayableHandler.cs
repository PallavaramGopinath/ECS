using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility.Enums;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class MemPayableHandler : IMemPayableHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public MemPayableHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<MemberDividendRunVM> RunEcsDividendAsync(DtoDividendCalculation calculation, string branch, decimal user, bool transfer)
        {
            var society = await _unitOfWork.General.GetSocietyData(branch);
            if ((society?.Bank_Type ?? 0).ToInstitutionType() != InstitutionType.ECS || calculation.PbleType != 1)
                throw new EcsRecoveryException("This dividend workflow is available only for ECS member dividends.");
            if (calculation.FromDate == default || calculation.ToDate < calculation.FromDate ||
                calculation.ToDate >= DateTime.MaxValue.Date ||
                !transfer && (!calculation.GeneralBodyApproved || !double.IsFinite(calculation.Roi) || calculation.Roi is <= 0 or > 100))
                throw new EcsRecoveryException("Enter a completed dividend period and confirm the General Body's approved dividend rate.");

            _unitOfWork.BeginTransaction();
            try
            {
                if (transfer) await _unitOfWork.EcsRecovery.LockRecoveryWritesAsync(branch);
                await _unitOfWork.MemberDepositPayment.LockAsync(branch);
                var day = await _unitOfWork.MemberDepositPayment.GetBusinessDayAsync(branch);
                if (day is not { Yr_Id: > 0 } || calculation.ToDate.Date >= day.Calendar_Date.Date)
                    throw new EcsRecoveryException("The dividend period must end before the open business day.");
                var map = await _unitOfWork.MapGeneral.GetMapGeneralAsync(branch);
                if (map.ShareCapital_Led_Id <= 0 || map.Dividend_Led_Id <= 0)
                    throw new EcsRecoveryException("Configure the branch's share capital and dividend ledgers first.");

                calculation.BrCode = branch;
                calculation.CreatedBy = user;
                calculation.YrId = day.Yr_Id;
                calculation.Ledger_Id = map.ShareCapital_Led_Id;
                calculation.CalculatedDate = calculation.TransferedDate = day.Calendar_Date.Date;
                var result = transfer
                    ? await _unitOfWork.MemPayable.TransferDividendAsync(calculation)
                    : await _unitOfWork.MemPayable.CalculateDividendAsync(calculation);
                if (result.PeriodId == 0)
                    throw new EcsRecoveryException(transfer
                        ? "There is no pending calculation for the selected dividend period."
                        : "The period overlaps an existing dividend run or has no dividend payable.");
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return result;
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }

        public async Task DiscardPendingEcsDividendAsync(decimal periodId, string branch)
        {
            var society = await _unitOfWork.General.GetSocietyData(branch);
            if ((society?.Bank_Type ?? 0).ToInstitutionType() != InstitutionType.ECS)
                throw new EcsRecoveryException("This dividend workflow is available only for ECS member dividends.");

            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.MemberDepositPayment.LockAsync(branch);
                if (!await _unitOfWork.MemPayable.DiscardPendingDividendAsync(periodId, branch))
                    throw new EcsRecoveryException("Only an untransferred dividend calculation can be discarded.");
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }

        public async Task<bool> AddMemPayableAsync(Mem_Payable memPayable)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.MemPayable.AddMemPayableAsync(memPayable);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Dividend calculation not saved");
            }
            return result;
        }

        public async Task<bool> EditMemPayableAsync(Mem_Payable memPayable)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.MemPayable.EditMemPayableAsync(memPayable);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Dividend calcuation not deleted");
            }
            return result;
        }
    }
}
