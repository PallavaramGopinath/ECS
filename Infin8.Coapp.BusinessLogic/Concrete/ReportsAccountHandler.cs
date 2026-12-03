using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class ReportsAccountHandler : IReportsAccountHandler
    {
        readonly IUnitOfWork _unitOfWork;
        private IUtilityHandler _utility;
        readonly IAccountsHandler _accountsHandler;
        public ReportsAccountHandler(IUnitOfWork unitOfWork, IUtilityHandler utility, IAccountsHandler accountsHandler)
        {
            _unitOfWork = unitOfWork;
            _utility = utility;
            _accountsHandler = accountsHandler;
        }
        public async Task<List<rptLedgerNameList>> GetLedgerNameList(string brCode)
        {
            return await _unitOfWork.ReportsAccount.GetLedgerNameList(brCode);
        }
        public async Task<List<rptDayBook2>> GetChittaBook(string fromDate, string toDate, decimal yrId, string brCode)
        {
            double OBAmount = 0, CBAmount = 0;
            string rsInWords = "";
            decimal cashLedId = 0;
            List<rptDayBook2> dayBookList = new List<rptDayBook2>();
            
            try
            {
                cashLedId = await _unitOfWork.Accounts.GetCashLedgerId(brCode);
                dayBookList = await _unitOfWork.ReportsAccount.GetChittaBook(fromDate, toDate , yrId, brCode);
                foreach (var dayBook in dayBookList)
                {
                    OBAmount = 0; CBAmount = 0;
                    (OBAmount, CBAmount) = await _unitOfWork.Accounts.GetLedgerOBAndCBAmount(cashLedId, yrId, dayBook.Voc_Date, brCode);
                    dayBook.Fin_db_ob = OBAmount;
                    dayBook.Fin_db_cb = CBAmount;
                    if (CBAmount > 0)
                        rsInWords = _utility.RupeesInWords(CBAmount);
                    else
                        rsInWords = "Zero";
                    dayBook.RsInWords = rsInWords;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return dayBookList;
        }
        public async Task<List<rptDayBook2>> GetDayBook(string fromDate, string toDate, decimal yrId, string brCode)
        {
            double OBAmount = 0, CBAmount = 0;
            string rsInWords = "";
            decimal cashledId = 0;
            List<rptDayBook2> dayBookList = new List<rptDayBook2>();
            try
            {
                cashledId = await _unitOfWork.Accounts.GetCashLedgerId(brCode);
                dayBookList = await _unitOfWork.ReportsAccount.GetDayBook(fromDate, toDate, yrId, brCode);
                //DateTime.TryParse(fromDate, out DateTime fromDateParse);
                DateTime.TryParse(toDate, out DateTime toDateParse);
                foreach (var dayBook in dayBookList)
                {
                    (OBAmount, CBAmount) = await _unitOfWork.Accounts.GetLedgerOBAndCBAmount(cashledId, yrId, toDateParse, brCode);
                    OBAmount = 0; CBAmount = 0;
                    (OBAmount, CBAmount) = await _unitOfWork.Accounts.GetLedgerOBAndCBAmount(cashledId, yrId, dayBook.Voc_Date, brCode);
                    dayBook.Fin_db_ob = OBAmount;
                    dayBook.Fin_db_cb = CBAmount;
                    if (CBAmount > 0)
                        rsInWords = _utility.RupeesInWords(CBAmount);
                    else
                        rsInWords = "Zero";
                    dayBook.RsInWords = rsInWords;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return dayBookList;
        }
        public async Task<List<rptFinGeneralLedger>> GetGeneralLedger(DateTime fromDate, DateTime toDate, List<decimal> glLedIdList, decimal yrId, string brCode)
        {
            List<rptFinGeneralLedger> glListFinal = new List<rptFinGeneralLedger>();    
            List<rptFinGeneralLedger> glList = new List<rptFinGeneralLedger>();
            int monthNo = 0;
            decimal ledId = 0;
            decimal cashledId = 0;
            double previousRpt = 0, previousPmt = 0, openingBalance = 0, closingBalance = 0;
            try
            {
                cashledId = await _unitOfWork.Accounts.GetCashLedgerId(brCode);
                glList = await _unitOfWork.ReportsAccount.GetGeneralLedger(fromDate, toDate, glLedIdList, yrId,brCode );
                if (glList != null && glList.Count > 0)
                {
                    foreach (var gl in glList)
                    {
                        if (monthNo != gl.GL_Date.Month || ledId != gl.Led_Id)
                        {
                            previousRpt =  await  _unitOfWork.Accounts.GetPreviousReceipt(gl.Led_Id,yrId , gl.GL_Date);
                            
                            previousPmt = await _unitOfWork.Accounts.GetPreviousPayment(gl.Led_Id,yrId , gl.GL_Date);

                            if (ledId == gl.Led_Id)
                            {
                                openingBalance =  await  _unitOfWork.Accounts.GetLedgerBalance(gl.Led_Id,yrId, gl.GL_Date,brCode);
                            }
                            monthNo = gl.GL_Date.Month;
                            if (ledId != gl.Led_Id)
                            {
                                openingBalance = 0; closingBalance = 0;
                                openingBalance = await  _unitOfWork.Accounts.GetLedgerBalance(gl.Led_Id,yrId, gl.GL_Date,brCode);
                                closingBalance = openingBalance;
                                ledId = gl.Led_Id;
                            }
                        }

                        switch (gl.Fnl_Id)
                        {
                            case 1: /// Assets
                            case 4: /// Expenditure
                                if (gl.Led_Id == cashledId)
                                    closingBalance += gl.Receipts - gl.Payments;
                                else
                                    closingBalance += gl.Payments - gl.Receipts;
                                break;
                            case 2: /// Liability
                            case 3: /// Income
                                closingBalance += gl.Receipts - gl.Payments;
                                break;
                        }
                        gl.OpeningBalance = openingBalance;
                        gl.ClosingBalance = closingBalance;
                        gl.PreviousPmt = previousPmt;
                        gl.PreviousRpt = previousRpt;

                        /// if ledger name is "" 
                        if (gl.Led_Name == "") gl.Led_Name = _unitOfWork.Accounts.GetLedgerNameByLedId(gl.Led_Id);
                    }
                }
                if(glList !=null) glListFinal = glList;
            }
            catch (Exception)
            {
                throw;
            }
            return glListFinal;
        }
        public async Task<List<rptFinBalanceSheet>> GetBalanceSheet(DateTime fromDate, DateTime toDate, decimal yrId, string brCode)
        {
            var balances = await _unitOfWork.Accounts.StatementLedgers(brCode, yrId, fromDate, toDate);
            var net = balances.Where(b => b.FinalId == 3).Sum(b => Math.Round(b.Closing, 2))
                - balances.Where(b => b.FinalId == 4).Sum(b => Math.Round(b.Closing, 2));
            return balances.Where(b => b.FinalId <= 2).OrderBy(b => b.FinalId).ThenBy(b => b.GroupOrder).ThenBy(b => b.LedgerOrder)
                .Select(b => new rptFinBalanceSheet
                {
                    Led_Id = b.LedgerId, Led_Name = b.LedgerName, Grp_Id = b.GroupId, Grp_Name = b.GroupName,
                    Fnl_Id = b.FinalId, Fnl_Name = b.FinalName, OB_Amt = (double)b.Opening, CB_Amt = (double)Math.Round(b.Closing, 2),
                    Profit = (double)Math.Max(0, net), Loss = (double)Math.Max(0, -net)
                }).ToList();
        }

        public async Task<List<rptFinLossAndProfit>> GetLossAndProfit(DateTime fromDate, DateTime toDate, decimal yrId, string brCode)
        {
            var balances = await _unitOfWork.Accounts.StatementLedgers(brCode, yrId, fromDate, toDate);
            var ordered = balances.OrderBy(b => b.GroupId).ThenBy(b => b.LedgerId);
            var expense = ordered.Where(b => b.FinalId == 4).ToList();
            var income = ordered.Where(b => b.FinalId == 3).ToList();
            return Enumerable.Range(0, Math.Max(expense.Count, income.Count)).Select(i =>
            {
                var left = expense.ElementAtOrDefault(i);
                var right = income.ElementAtOrDefault(i);
                return new rptFinLossAndProfit
                {
                    LLed_Id = left?.LedgerId ?? 0, LLed_Name = left?.LedgerName, LAmount = (double)Math.Round(left?.Closing ?? 0, 2),
                    PLed_Id = right?.LedgerId ?? 0, PLed_Name = right?.LedgerName, PAmount = (double)Math.Round(right?.Closing ?? 0, 2)
                };
            }).ToList();
        }
        public async Task<List<rptFinReceiptAndCharges>> GetReceiptAndCharges(DateTime fromDate, DateTime toDate, decimal yrId,string brCode)
        {
            return await _unitOfWork.ReportsAccount.GetReceiptAndCharges(fromDate, toDate, yrId,brCode);
        }
    }
}
