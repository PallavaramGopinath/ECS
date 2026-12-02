using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class FinVoucherTrnHandler : IFinVoucherTrnHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public FinVoucherTrnHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public Task<PostedVoucherPrintVM?> GetApprovedVoucherAsync(decimal vocId, string brCode) =>
            _unitOfWork.FinVoucherTrn.GetApprovedVoucherAsync(vocId, brCode);

        public async Task<bool> AddFinVoucherTrnAsync(Fin_Voucher_Trn finVoucherTrn)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.FinVoucherTrn.AddFinVoucherTrnAsync(finVoucherTrn);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Payment voucher details not saved");
            }
            return result;
        }

        public async Task<bool> AddFinVoucherTrnList(List<Fin_Voucher_Trn> finVoucherTrnList)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.FinVoucherTrn.AddFinVoucherTrnList(finVoucherTrnList);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Payment voucher details not saved");
            }
            return result;
        }

        public async Task<bool> EditFinVoucherTrnAsync(Fin_Voucher_Trn finVoucherTrn)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.FinVoucherTrn.EditFinVoucherTrnAsync(finVoucherTrn);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Payment voucher details not deleted");
            }
            return result;
        }

        public async Task<double> GetLedgerBalanceByLedIdAsync(decimal ledId, decimal yearId, string brCode)
        {
            decimal cashLedId = 0;
            cashLedId = await _unitOfWork.MapGeneral.GetCashLedgerIdAsync(brCode);
            return await _unitOfWork.FinVoucherTrn.GetLedgerBalanceByLedIdAsync(ledId, cashLedId, yearId);

        }

        public async Task<DtoVoucher> GetTransactionById(decimal vocId, string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetTransactionById(vocId, brCode);
        }

        public async Task<DtoVoucher> GetTransactionByIds(decimal vocId, decimal yrId, string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetTransactionByIds(vocId,yrId, brCode);
        }

        public async Task<DtoVoucher> GetTransactionByNo(string rptNo, string pmtNo, decimal yrId,string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetTransactionByNo(rptNo, pmtNo, yrId,brCode);
        }

        public async Task<List<FinBal>> GetLedgerBalanceMonthWise(decimal ledId, decimal yrId, string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetLedgerBalanceMonthWise(ledId, yrId, brCode);
        }

        public async Task<List<FinBalGL>> GetLedgerBalanceDateWise(decimal ledId, decimal yrId, int month, int year, string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetLedgerBalanceDateWise(ledId,yrId,month,year, brCode);
        }

        public async Task<List<FinBalVoucherTrn>> GetLedgerBalanceSlipWise(decimal ledId, decimal yrId, DateTime vocDate, string brCode)
        {
            return await _unitOfWork.FinVoucherTrn.GetLedgerBalanceSlipWise(ledId, yrId,vocDate , brCode);
        }

        
    }
}
