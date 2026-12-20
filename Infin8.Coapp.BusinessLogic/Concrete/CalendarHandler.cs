using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class CalendarHandler : ICalendarHandler
    {
        readonly IUnitOfWork _unitOfWork;
        readonly IUtilityHandler _UtilityHandler;
        readonly ITermDepositTrnHandler _TermDepositTrnHandler;
        readonly IStagingMasterHandler _stagingMasterHandler;
        readonly IStagingDetailsHandler _stagingDetailsHandler;
        readonly IStagingHistoryHandler _stagingHistoryHandler;
        readonly IStagingBalanceHandler _stagingBalanceHandler;
        readonly IEcsDemandHandler _ecsDemandHandler;
        readonly EcsDepositInterestHandler _interest;
        public CalendarHandler(EcsDepositInterestHandler interest, IUnitOfWork unitOfWork, IUtilityHandler utilityHandler, ITermDepositTrnHandler termDepositTrnHandler
            , IStagingMasterHandler stagingMasterHandler, IStagingDetailsHandler stagingDetailsHandler, 
            IStagingHistoryHandler stagingHistoryHandler, IStagingBalanceHandler stagingBalanceHandler,
            IEcsDemandHandler ecsDemandHandler)
        {
            _ecsDemandHandler = ecsDemandHandler;
            _interest = interest;
            _unitOfWork = unitOfWork;
            _UtilityHandler = utilityHandler;
            _TermDepositTrnHandler = termDepositTrnHandler;
            _stagingMasterHandler = stagingMasterHandler;
            _stagingDetailsHandler = stagingDetailsHandler;
            _stagingHistoryHandler = stagingHistoryHandler;
            _stagingBalanceHandler = stagingBalanceHandler;
        }
        public Task<CalendarYearVM> GetCalendarYearAsync(string brCode, DateTime fromDate) =>
            _unitOfWork.Calendars.GetCalendarYearAsync(brCode, fromDate);

        public Task<CalendarYearVM> CreateCalendarYearAsync(string brCode, DateTime fromDate, decimal createdBy) =>
            _unitOfWork.Calendars.CreateCalendarYearAsync(brCode, fromDate, createdBy);

        public async Task<bool> VerifyDayBegin(string brCode)
        {
            return await _unitOfWork.Calendars.VerifyDayBegin(brCode);
        }
        public async Task<DateTime> GetCurrentDate(string brCode)
        {
            return await _unitOfWork.Calendars.GetCurrentDate(brCode);
        }
        public async Task<int> UpdateCalendarStatus(DateTime currentDate, string brCode, string newStatus)
        {
            return await _unitOfWork.Calendars.UpdateCalendarStatus(currentDate, brCode, newStatus);
        }

        public async Task<bool> DayEndProcess(DtoDayProcess dayProcess)
        {
            bool result = false;
            List<decimal> fdIdList = new();
            List<FDDetailsVM> fdList = new();
            List<TermDeposit_Trn> fdInterestCalculatedList = new();
            List<Staging_Master> masterList = new();
            List<Staging_Details> stagingDetailsList = new();
            List<DtoAccountsBalance> accountsBalanceList = new();
            try
            {
                _unitOfWork.BeginTransaction();
                await _unitOfWork.MemberDepositPayment.LockAsync(dayProcess.BrCode!);

                // A day with no Maker/Checker (staging) transactions must still close: ECS demand, recovery and
                // migrated vouchers post without staging rows. Empty lists just skip steps 3-4 and 10-11.
                #region Step 1: Get staging master list
                var masterResult = await _stagingMasterHandler.GetStagingMasterListByDate(dayProcess.ProcessDate, dayProcess.BrCode!);
                if (masterResult != null && masterResult.Any())
                {
                    masterList = masterResult.ToList();
                }
                #endregion

                #region Step 2: Get staging_details list
                var detailsResult = await _stagingDetailsHandler.GetStagingDetailsByDate(dayProcess.ProcessDate, dayProcess.BrCode!);
                if(detailsResult != null && detailsResult.Any())
                {
                    stagingDetailsList = detailsResult.ToList();
                }
                #endregion

                if (stagingDetailsList.Any())
                {
                    #region  Step 3: Create new staging_history records with new IDs
                    //Id = maxId + index + 1, // Generate new unique ID update in staging history repository
                    var stagingHistories = stagingDetailsList.Select((sd, index) => new Staging_History
                    {
                        Id =0,
                        Staging_Id = sd.Staging_Id,
                        Member_Id = sd.Member_Id,
                        Ledger_Id = sd.Ledger_Id,
                        Related_Account_Id = sd.Related_Account_Id,
                        Receipt_Amount = sd.Receipt_Amount,
                        Payment_Amount = sd.Payment_Amount,
                        Module_Name = sd.Module_Name,
                        Cash_Or_Adjustment = sd.Cash_Or_Adjustment,
                        Related_Account_Data = sd.Related_Account_Data,
                        Created_By = sd.Created_By,
                        Created_Date = sd.Created_Date,
                        Checked_By = sd.Checked_By,
                        Checked_Date = sd.Checked_Date,
                        Staging_Status = sd.Staging_Status,
                        BrCode = sd.BrCode,
                        Cheque_No = sd.Cheque_No,
                        Cheque_Date = sd.Cheque_Date,
                        Issue_Bank_Name = sd.Issue_Bank_Name,
                        Voc_Id = sd.Voc_Id,
                        CashReceipt_Amount = sd.CashReceipt_Amount,
                        CashPayment_Amount = sd.CashPayment_Amount,
                        AdjustmentReceipt_Amount = sd.AdjustmentReceipt_Amount,
                        AdjustmentPayment_Amount = sd.AdjustmentPayment_Amount,
                        Security_Type = sd.Security_Type,
                    }).ToList();

                    #endregion

                    #region Step 4: Insert staging history
                    var addHistoryResult = await  _stagingHistoryHandler.AddStagingHistoryList(stagingHistories);
                    if(addHistoryResult == false )
                    {
                        dayProcess.Message = "Push staging data to staging history failed";
                        goto ErrorDayEndProcess;
                    }
                    #endregion
                }

                #region Step 5:  Calculate interest on fixed deposits
                if (await _interest.IsEcs(dayProcess.BrCode!))
                {
                    try
                    {
                        await _interest.CloseAsync(dayProcess);
                    }
                    catch (Exception ex)
                    {
                        dayProcess.Message = "Deposit interest: " + ex.GetBaseException().Message;
                        goto ErrorDayEndProcess;
                    }
                }
                else
                {
                    fdIdList = await _TermDepositTrnHandler.GetFDIdListForDayEndCalculation(dayProcess.ProcessDate.Day, dayProcess.BrCode!);
                    if(fdIdList != null && fdIdList.Any())
                    {
                        fdList = await _TermDepositTrnHandler.GetFDPayableByTDIdsAsync(fdIdList.ToArray(), dayProcess.ProcessDate, 7, dayProcess.BrCode!);
                        foreach (var fd in fdList)
                        {
                            TermDeposit_Trn tdTrn = new();
                            tdTrn = Utility.GetModalObject.GetTermDepositTrn(0, dayProcess.ProcessDate, fd.FDId, 0, 0, 0, fd.FDIntCalculatedNow, fd.FDIntCalculatedDateNow, 0, 0, 0, null, 0, 0, 0, null, null, false, false, 0, dayProcess.Created_By, dayProcess.YrId, 0, 0, dayProcess.BrCode!);
                            fdInterestCalculatedList.Add(tdTrn);
                        }
                        result = await _unitOfWork.TermDepositTrn.AddTermDepositTrnListAsync(fdInterestCalculatedList);
                        if (result == false)
                        {
                            dayProcess.Message = "Calculation if interest payable for fixed deposit(s) failed";
                            goto ErrorDayEndProcess;
                        }
                    }

                }
                #endregion

                #region Step 6:  Calculate payable on Recurring Deposit
                #endregion

                #region Step 7:  Calculate demand on loans on due date
                // ECS only: on the last business day of the month, calculate (not post) next month's demand
                // (spec 12). It skips itself for other societies and other days; a failure aborts Day End.
                try
                {
                    var demandMessage = await _ecsDemandHandler.CalculateForDayEndAsync(dayProcess.ProcessDate,
                        dayProcess.Created_By, dayProcess.YrId, dayProcess.BrCode!);
                    if (demandMessage != null) Console.WriteLine($"Day End {dayProcess.BrCode}: {demandMessage}");
                }
                catch (Exception demandEx)
                {
                    dayProcess.Message = "Demand calculation failed: " + demandEx.GetBaseException().Message;
                    goto ErrorDayEndProcess;
                }
                #endregion

                #region Step 8:  if year end calculate interest on provident fund
                #endregion

                #region Step 9:  Insert staging balance
                var resultAddStagingBalance = await _stagingBalanceHandler.AddStagingBalance(dayProcess.YrId, dayProcess.ProcessDate,  dayProcess.Created_By, dayProcess.BrCode!);
                if (resultAddStagingBalance == false)
                {
                    dayProcess.Message = "Addition of staginb balance failed";
                    goto ErrorDayEndProcess;
                }
                #endregion 

                #region Step 10: delete staging_master and staging_details table and push to staging_history
                var masterDeleteResult = await _stagingMasterHandler.DeleteStagingMaster(masterList);
                if (masterDeleteResult == false)
                {
                    dayProcess.Message = "Deletetion of staging master data failed";
                    goto ErrorDayEndProcess;
                }
                #endregion

                #region Step 11: Delete staging details data
                var detailsDeleteResult = await _stagingDetailsHandler.DeleteStagingDetails(stagingDetailsList);
                if (detailsDeleteResult == false)
                {
                    dayProcess.Message = "Deletetion of staging details data failed";
                    goto ErrorDayEndProcess;
                }
                #endregion

                #region Step 12: Close the date
                var resultCalendarUpdate = await _unitOfWork.Calendars.UpdateCalendarStatus(dayProcess.ProcessDate, dayProcess.BrCode!, "E");
                if(resultCalendarUpdate  == 0)
                {
                    dayProcess.Message = "Day not marked on the date " + dayProcess.ProcessDate.ToString("yyyy-MM-dd");
                    goto ErrorDayEndProcess;
                }
                #endregion
            CompleteDayProcess:
                    _unitOfWork.CommitTransaction();
                    result = true;
                return result;
            ErrorDayEndProcess:
                _unitOfWork.RollBack();
                result = false;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                dayProcess.Message = "Day end failed: " + ex.GetBaseException().Message;
                _unitOfWork.RollBack();
                result = false;
            }
            return result;
        }

        public async Task<bool> CanBeginDay(string brCode)
        {
            return await _unitOfWork.Calendars.CanBeginDay(brCode);
        }

        public async Task<DateTime> DayBeginProcess(string brCode)
        {
            return await _unitOfWork.Calendars.DayBeginProcess(brCode);
        }

        public async Task<List<decimal>> GetFixedDepositIdForInterestCalculation(string tdSchemeType, DateTime toDate, string brCode)
        {
            return await _unitOfWork.Calendars.GetFixedDepositIdForInterestCalculation(tdSchemeType, toDate, brCode);
        }

        public  bool IsMonthEnd(DateTime date)
        {
            // Check if the next day is in a different month
            return date.AddDays(1).Month != date.Month;
        }

        public  bool IsYearEnd(DateTime date)
        {
            // Check if it's March 31st (financial year end)
            return date.Month == 3 && date.Day == 31;
        }

        //public static (bool isMonthEnd, bool isYearEnd) CheckDate(DateTime date)
        //{
        //    return (IsMonthEnd(date), IsYearEnd(date));
        //}
    }
}
