using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class ReportsTermDepositsHandler : IReportsTermDepositsHandler
    {
        readonly IUnitOfWork _unitOfWork;
        readonly IUtilityHandler _UtilityHandler;
        public ReportsTermDepositsHandler(IUnitOfWork unitOfWork, IUtilityHandler utility )
        {
            _unitOfWork = unitOfWork;
            _UtilityHandler = utility;
        }

        //public async Task<rptFDBond> GetFDBondPreprinted(decimal vocId)
        //{
        //    rptFDBond fDBond = new rptFDBond();

        //    try
        //    {
        //        var fDBondTmp = await _unitOfWork.ReportsTermDeposits.GetFDBondPreprinted(vocId);
        //        if (fDBondTmp != null) fDBond = fDBondTmp;
        //        fDBond.RsInWords = _UtilityHandler.RupeesInWords(fDBond.DepositAmount);
        //    }
        //    catch (Exception)
        //    {
        //        throw;
        //    }
        //    return fDBond;
        //}

        public async Task<List<DropdownItem>> GetTDNos(string TDSchemeType, DateTime fromDate, DateTime toDate, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetTDNos(TDSchemeType, fromDate, toDate,brCode );
        }

        public async Task<List<DropdownItem>> GetTDNos(decimal memId, string TDSchemeType, DateTime fromDate, DateTime toDate, string brCode)
        {
           return await _unitOfWork.ReportsTermDeposits.GetTDNos(memId,TDSchemeType,fromDate, toDate,brCode);
        }
        public async Task<List<rptTDRefundBetweenDates>> GetFDRefundBetweenDated(DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetFDRefundBetweenDated(fromDate, toDate, TDSchemeType, brCode);
        }

        public async Task<List<rptTermDepositPayable>> GetTermDepositMaturityPayable(DateTime asOnDate, string tdSchemeType, string brCode)
        {
            return await PayableAsync(asOnDate,tdSchemeType,brCode,true);
        }

        public async Task<List<rptFDOutstanding>> GetTermDepositOutstanding(DateTime asOnDate, string TDSchemeType, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetTermDepositOutstanding(asOnDate, TDSchemeType, brCode);
        }

        public async Task<List<rptFDOutstanding>> GetTermDepositOutstandingIndividual(decimal memId, DateTime asOnDate, string TDSchemeType, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetTermDepositOutstandingIndividual(memId, asOnDate, TDSchemeType , brCode );
        }

        public async Task<List<rptTermDepositPayable>> GetTermDepositPayable(DateTime asOnDate, string tdSchemeType, string brCode)
        {
            return await PayableAsync(asOnDate,tdSchemeType,brCode,false);
        }

        private async Task<List<rptTermDepositPayable>> PayableAsync(DateTime date, string type, string branch, bool maturity)
        {
            var day = DateOnly.FromDateTime(date);
            var repository = _unitOfWork.DepositInterest;
            if (type is not ("F" or "C" or "R") || await repository.CutoverAsync(branch,day) == null)
                return maturity ? await _unitOfWork.ReportsTermDeposits.GetTermDepositMaturityPayable(date,type,branch)
                    : await _unitOfWork.ReportsTermDeposits.GetTermDepositPayable(date,type,branch);
            var book = await repository.ReadAsync(branch,date.Date,historical:true);
            var bands = type == "R" ? await _unitOfWork.EcsRdReceipt.GetPenalTemplatesAsync(
                book.Accounts.Select(m => (decimal)m.TDScheme_Id).Distinct(),branch) : [];
            List<rptTermDepositPayable> result = [];
            foreach (var m in book.Accounts.OrderBy(m => m.TDScheme_Id).ThenBy(m => m.TD_No))
            {
                if (!book.Schemes.TryGetValue(m.TDScheme_Id,out var s) || s.TDSchemeType != type ||
                    maturity && m.MaturityDate.Date > date.Date) continue;
                var rows = book.Rows[m.TD_Id];
                var received = rows.Sum(t => (decimal)t.DepositReceiptAmount);
                var principal = received-rows.Sum(t => (decimal)t.DepositPaidAmount);
                if (principal <= 0) continue;
                var paid = rows.Sum(t => (decimal)t.InterestPaidAmount);
                var calculated = rows.Sum(t => (decimal)t.InterestCalculatedAmount);
                decimal? refund = type == "R" && date.Date >= m.MaturityDate.Date
                    ? EcsDailyDepositInterest.RdMaturity(m,received,bands) : null;
                var pos = EcsDailyDepositInterest.Position(m,type,day,calculated,paid,refund);
                if (!maturity && pos.Due <= 0) continue;
                result.Add(new() {
                    TD_Id=m.TD_Id, TD_No=m.TD_No, TDScheme_Id=m.TDScheme_Id, TDScheme_Name=s.TDScheme_Name,
                    TDSchemeType=type, TDH_Name=m.TDH_Name, ValueDate=m.ValueDate, MaturityDate=m.MaturityDate,
                    Trn_Date=rows.Max(t => t.Trn_Date), DepositAmount=m.DepositAmount, DepositReceiptAmount=(double)received,
                    PeriodInMonths=m.PeriodInMonths, PeriodInDays=m.PeriodInDays, RateOfInterest=m.RateOfInterest,
                    InterestCalculatedAmount=(double)calculated, InterestPaidAmount=(double)paid,
                    InterestAppliedDate=pos.Applied?.ToDateTime(TimeOnly.MinValue), IntPayable=(double)pos.Due,
                    TotalPayable=(double)(pos.Due+(maturity ? principal : 0)) });
            }
            return result;
        }

        public async Task<List<rptTermDepositRegister>> GetTermDepositRegister(List<decimal> TDIdList, DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetTermDepositRegister(TDIdList, fromDate, toDate, TDSchemeType, brCode);
        }

        public async Task<List<rptTDNewBetweenDates>> GetTermDepositReceivedDuringPeriod(DateTime fromDate, DateTime toDate, string TDSchemeType, string brCode)
        {
            return await _unitOfWork.ReportsTermDeposits.GetTermDepositReceivedDuringPeriod(fromDate, toDate, TDSchemeType, brCode);
        }
    }
}
