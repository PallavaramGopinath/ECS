using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics.Internal;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Infin8.Coapp.Repository
{
    public class CalendarRepository : Repository<Business_Day>, ICalendarRepository
    {
        /// <summary>
        /// Calendar_Status N=> Day not processed, B=> Day Begin, E=> Day End, H=> Holiday Date
        /// </summary>
        public CSISContext CSISContext => (CSISContext)Context;
        public CalendarRepository(DbContext context) : base(context)
        {
        }
        public async Task<CalendarYearVM> GetCalendarYearAsync(string brCode, DateTime fromDate)
        {
            if (fromDate.Month != 4 || fromDate.Day != 1)
                throw new ArgumentException("A financial year must start on 1 April.");

            var toDate = fromDate.AddYears(1).AddDays(-1);
            var year = await CSISContext.Fin_Yr_Master.AsNoTracking()
                .Where(x => x.BrCode == brCode && x.From_Date == fromDate && x.To_Date == toDate)
                .Select(x => (decimal?)x.Yr_Id).FirstOrDefaultAsync();
            var count = await CSISContext.Business_Day.AsNoTracking()
                .CountAsync(x => x.BrCode == brCode && x.Calendar_Date >= fromDate && x.Calendar_Date <= toDate);

            return new CalendarYearVM
            {
                BrCode = brCode,
                FromDate = fromDate,
                ToDate = toDate,
                YrId = year,
                ExistingDays = count,
                ExpectedDays = (toDate - fromDate).Days + 1,
                Message = year == null ? "Create the matching financial year before generating its calendar."
                    : count > 0 ? $"{count} calendar dates already exist for this branch and year."
                    : "Ready to create the calendar."
            };
        }

        public async Task<CalendarYearVM> CreateCalendarYearAsync(string brCode, DateTime fromDate, decimal createdBy)
        {
            await using var transaction = await CSISContext.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await new MemberDepositPaymentRepository(CSISContext).LockAsync(brCode);
            var state = await GetCalendarYearAsync(brCode, fromDate);
            if (state.YrId == null || state.ExistingDays != 0)
                return state;

            var nextId = await CSISContext.Business_Day
                .Where(x => x.BrCode == brCode)
                .MaxAsync(x => (decimal?)x.Calendar_Id) ?? 0;
            if (nextId == 0 && !decimal.TryParse(brCode + "0000001", out nextId))
                throw new InvalidOperationException("The branch code cannot be used to allocate calendar IDs.");
            var days = new List<Business_Day>(state.ExpectedDays);
            for (var date = state.FromDate; date <= state.ToDate; date = date.AddDays(1))
            {
                days.Add(new Business_Day
                {
                    Calendar_Id = ++nextId,
                    Calendar_Date = date,
                    Calendar_Status = date.DayOfWeek == DayOfWeek.Sunday || IsSecondOrFourthSaturdays(date) ? "H" : "N",
                    Calendar_Delete = false,
                    Usr_Id = createdBy,
                    Yr_Id = state.YrId.Value,
                    BrCode = brCode
                });
            }
            await CSISContext.Business_Day.AddRangeAsync(days);
            await CSISContext.SaveChangesAsync();
            await transaction.CommitAsync();
            state.ExistingDays = days.Count;
            state.Created = true;
            state.Message = $"Created {days.Count} calendar dates.";
            return state;
        }

        public async Task<bool> VerifyDayBegin(string brCode)
        {
            bool result = false;
            var verifyDate = await CSISContext.Business_Day
                            .Where(x => x.Calendar_Status == "N" && x.BrCode == brCode)
                            .CountAsync();
            if (verifyDate > 0) { result = true; }
            return result;
        }
        public async Task<DateTime> GetCurrentDate(string brCode)
        {
            var currentDate = await CSISContext.Business_Day
                .Where(c => c.BrCode == brCode && !c.Calendar_Delete &&
                    (c.Calendar_Status == "B" || c.Calendar_Status == "N"))
                .OrderBy(c => c.Calendar_Status == "B" ? 0 : 1)
                .ThenBy(c => c.Calendar_Date)
                .Select(c => (DateTime?)c.Calendar_Date)
                .FirstOrDefaultAsync();
            return currentDate ?? throw new InvalidOperationException($"No open or next business day exists for branch {brCode}.");
        }
        public async Task<int> UpdateCalendarStatus(DateTime currentDate, string brCode, string newStatus)
        {
            if (newStatus=="B" && await CSISContext.Ecs41Cutover.AnyAsync(c=>c.BrCode==brCode && c.Enabled))
            {
                await using var tx=await CSISContext.Database.BeginTransactionAsync();
                await new MemberDepositPaymentRepository(CSISContext).LockAsync(brCode);
                if (await CSISContext.Business_Day.AnyAsync(c=>c.BrCode==brCode && !c.Calendar_Delete && c.Calendar_Status=="B") ||
                    await CSISContext.EcsDayEndSummary.AnyAsync(s=>s.BrCode==brCode && s.BusinessDate==DateOnly.FromDateTime(currentDate)))
                    return 0;
                var changed=await CSISContext.Business_Day.Where(c=>c.BrCode==brCode && !c.Calendar_Delete &&
                    c.Calendar_Date==currentDate && c.Calendar_Status=="N").ExecuteUpdateAsync(u=>u.SetProperty(c=>c.Calendar_Status,"B"));
                if (changed!=1) return 0;
                await tx.CommitAsync();
                return changed;
            }
            return await CSISContext.Business_Day
                .Where(b => b.Calendar_Date == currentDate && b.BrCode == brCode)
                .ExecuteUpdateAsync(b => b.SetProperty(x => x.Calendar_Status, newStatus));
        }
        public async Task<bool> CanBeginDay(string brCode)
        {
            bool result = true;
            try
            {
                var query = await CSISContext.Business_Day.Where(x => x.Calendar_Status == "B" && x.BrCode == brCode && !x.Calendar_Delete).CountAsync();
                if (query > 0) result = false; else result = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                result = false;
            }
            return result;
        }
        public async Task<bool> DayEndProcess(string brCode)
        {
            /// grok suggestion
            bool result = false;
            decimal cashLedId = CSISContext.Map_General.Where(x => x.BrCode == brCode).Select(x => x.Cash_Led_Id).FirstOrDefault();
            List<Staging_Details> stagingDetailsList = new();
            try
            {

                /// update business_day 'B' with current day 'E'
                var recordsToUpdate = from bd in CSISContext.Business_Day
                                      where bd.BrCode == brCode && bd.Calendar_Status == ((char)Status.DayBegin).ToString()
                                      select bd;

                foreach (var record in recordsToUpdate)
                {
                    record.Calendar_Status = ((char)Status.DayEnd).ToString();
                }

                CSISContext.SaveChanges();

                // Step 1: Retrieve all records from staging_details
                var stagingDetails = await (from sd in CSISContext.Staging_Details
                                            select sd).ToListAsync();
                if (!stagingDetails.Any())
                {
                    //await transaction.CommitAsync();
                    return false; // No records to process
                }

                /// push staging_details to staging_history
                // Step 2: Get the maximum ID from staging_history to generate new IDs
                var maxId = await CSISContext.Staging_History.AnyAsync()
                    ? await CSISContext.Staging_History.MaxAsync(sh => sh.Id)
                    : 0;
                #region  Step 3: Create new staging_history records with new IDs
                var stagingHistories = stagingDetails.Select((sd, index) => new Staging_History
                {
                    Id = maxId + index + 1, // Generate new unique ID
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
                    CashPayment_Amount = sd.CashPayment_Amount ,
                    AdjustmentReceipt_Amount = sd.AdjustmentReceipt_Amount ,
                    AdjustmentPayment_Amount = sd.AdjustmentPayment_Amount,
                    Security_Type = sd.Security_Type,
                    Narration = sd.Narration,
                }).ToList();
                #endregion 

                // Step 4: Add records to staging_history
                CSISContext.Staging_History.AddRange(stagingHistories);
                // Step 5: Delete all records from staging_details
                CSISContext.Staging_Details.RemoveRange(stagingDetails);
                // Step 6: Save changes
                await CSISContext.SaveChangesAsync();

                #region  Step 7: Calculate balance changes per ledger_id and brcode
                var balanceChanges = await (from sd in CSISContext.Staging_Details
                                            where sd.Staging_Status == "V"
                                            group sd by new { sd.Ledger_Id, sd.BrCode } into g
                                            select new
                                            {
                                                LedgerId = g.Key.Ledger_Id,
                                                Brcode = g.Key.BrCode,
                                                Receipt_Amount = g.Sum(x => x.Receipt_Amount),
                                                Payment_Amount = g.Sum(x => x.Payment_Amount),
                                                NetAmount = g.Sum(x => x.Receipt_Amount - x.Payment_Amount)
                                            }).ToListAsync();
                #endregion

                #region  Step 8: Get the maximum ID from ledger_balances for new ID generation
                var maxBalanceId = await CSISContext.Staging_Balance.AnyAsync()
                    ? await CSISContext.Staging_Balance.MaxAsync(lb => lb.Id)
                    : 0;
                // Step 9: Update or insert ledger balances
                var ledgerBalances = new List<Staging_Balance>();
                var createdBy = 110010000001;
                var currentDate = DateTime.Today;
                #endregion 

                #region Step 9: Update Staging_Balance table
                /// Fetch staging details where staging_status ='V'

                #region  Iterate non-linked accounts commented
                //double balanceAmt = 0;
                //foreach (var change in balanceChanges)
                //{
                //    // Check if a balance record exists for this ledger_id, brcode, and date

                //    var existingBalance = await CSISContext.Staging_Balance
                //        .FirstOrDefaultAsync(lb => lb.Ledger_Id == change.LedgerId &&
                //                                  lb.BrCode == change.Brcode &&
                //                                  lb.Balance_Date == currentDate);


                //    if (existingBalance != null)
                //    {
                //        switch (existingBalance.Fnl_Id )
                //        {
                //            case 1:
                //            case 4:
                //                if (existingBalance.Ledger_Id == cashLedId)
                //                {
                //                    existingBalance.Balance_Amount += change.Receipt_Amount - change.Payment_Amount; /// rptAmt - pmtAmt;
                //                }
                //                else
                //                {
                //                    existingBalance.Balance_Amount += change.Payment_Amount - change.Receipt_Amount; ///  pmtAmt - rptAmt;
                //                }
                //                break;
                //            case 2:
                //            case 3:
                //                existingBalance.Balance_Amount += change.Receipt_Amount - change.Payment_Amount; /// rptAmt - pmtAmt;
                //                break;
                //        }
                //        // Update existing balance
                //        //existingBalance.Balance_Amount += change.NetAmount;
                //        existingBalance.Created_By = createdBy;
                //        existingBalance.Created_Date = DateTime.Now;
                //    }
                //    else
                //    {
                //        balanceAmt = 0;
                //        var fnlId = (from fl in CSISContext.Fin_Ledger
                //                     join fg in CSISContext.Fin_Ledger_Grp
                //                         on fl.Grp_Id equals fg.Grp_Id
                //                     where fl.Led_Id == change.LedgerId
                //                     select fg.Fnl_Id).FirstOrDefault();
                //        switch (fnlId)
                //        {
                //            case 1:
                //            case 4:
                //                if (change.LedgerId == cashLedId)
                //                {
                //                    balanceAmt = change.Receipt_Amount - change.Payment_Amount; /// rptAmt - pmtAmt;
                //                }
                //                else
                //                {
                //                    balanceAmt += change.Payment_Amount - change.Receipt_Amount; ///  pmtAmt - rptAmt;
                //                }
                //                break;
                //            case 2:
                //            case 3:
                //                balanceAmt += change.Receipt_Amount - change.Payment_Amount; /// rptAmt - pmtAmt;
                //                break;
                //        }
                //        // Create new balance record
                //        ledgerBalances.Add(new Staging_Balance
                //        {
                //            Id = maxBalanceId + ledgerBalances.Count + 1,
                //            Ledger_Id = change.LedgerId,
                //            BrCode = change.Brcode,
                //            Balance_Date = currentDate,
                //            Balance_Amount = balanceAmt ,
                //            Created_By = createdBy,
                //            Created_Date = DateTime.Now
                //        });
                //    }
                //}
                #endregion

                /// get fin_voucher_trn with staging_details.voc_id 
                
                var staginTransactions = await (
                    from sd in CSISContext.Staging_Details
                    join vt in CSISContext.Fin_Voucher_Trn
                        on sd.Voc_Id equals vt.Voc_Id
                    join fl in CSISContext.Fin_Ledger
                        on vt.Led_Id equals fl.Led_Id
                    join fg in CSISContext.Fin_Ledger_Grp
                        on fl.Grp_Id equals fg.Grp_Id
                    where sd.Staging_Status == "V"
                    select new
                    {
                        fnl_id = fg.Fnl_Id,
                        led_Id = vt.Led_Id,
                        voc_rpt = vt.Voc_Rpt,
                        voc_pmt = vt.Voc_Pmt,
                        brCode = vt.BrCode
                    }).ToListAsync();

                double balanceAmt = 0;
                foreach (var trn in staginTransactions)
                {
                    var existingBalance = await CSISContext.Staging_Balance
                        .FirstOrDefaultAsync(lb => lb.Ledger_Id == trn.led_Id &&
                                                  lb.BrCode == trn.brCode &&
                                                  lb.Accounting_Date == currentDate);
                    if (existingBalance != null)
                    {
                        switch (trn.fnl_id)
                        {
                            case 1:
                            case 4:
                                if (existingBalance!.Ledger_Id == cashLedId)
                                {
                                    existingBalance!.Closing_Balance  += trn.voc_rpt - trn.voc_pmt; /// rptAmt - pmtAmt;
                                }
                                else
                                {
                                    existingBalance!.Closing_Balance += trn.voc_pmt - trn.voc_rpt; ///  pmtAmt - rptAmt;
                                }
                                break;
                            case 2:
                            case 3:
                                existingBalance!.Closing_Balance += trn.voc_rpt - trn.voc_pmt; /// rptAmt - pmtAmt;
                                break;
                        }
                    }
                    else
                    {
                        balanceAmt = 0;
                        var fnlId = (from fl in CSISContext.Fin_Ledger
                                     join fg in CSISContext.Fin_Ledger_Grp
                                         on fl.Grp_Id equals fg.Grp_Id
                                     where fl.Led_Id == trn.led_Id
                                     select fg.Fnl_Id).FirstOrDefault();
                        switch (fnlId)
                        {
                            case 1:
                            case 4:
                                if (trn.led_Id == cashLedId)
                                {
                                    balanceAmt = trn.voc_rpt - trn.voc_pmt; /// rptAmt - pmtAmt;
                                }
                                else
                                {
                                    balanceAmt += trn.voc_pmt - trn.voc_rpt; ///  pmtAmt - rptAmt;
                                }
                                break;
                            case 2:
                            case 3:
                                balanceAmt += trn.voc_rpt - trn.voc_pmt; /// rptAmt - pmtAmt;
                                break;
                        }
                        // Create new balance record
                        ledgerBalances.Add(new Staging_Balance
                        {
                            Id = maxBalanceId + ledgerBalances.Count + 1,
                            Ledger_Id = trn.led_Id,
                            BrCode = trn.brCode,
                            Accounting_Date = currentDate,
                            Closing_Balance = balanceAmt,
                            Created_By = createdBy,
                            Created_Date = DateTime.Now
                        });
                    }
                }

                #endregion

                /// Step 10: Add new ledger balance records
                CSISContext.Staging_Balance.AddRange(ledgerBalances);
                await CSISContext.SaveChangesAsync();

                ///Step 11:  Calculate Loan interest will be carried at CalendarHandler

                /// Step 12: Calculate Fixed deposit interest will be carried at CalendarHandler

                /// stip 13: Calculate Recurring deposit interest will be carried at CalendarHandler

                result = true;

            }
            catch (Exception ex)
            {
                result = false;
                Console.Write("Error in day end process" + ex.ToString());
            }
            return result;
        }
        /// <summary>Spec 46 §3.2. Only a begun day (B) is open; a day not begun (N) never is.</summary>
        public async Task<BusinessDayStateVM> GetDayStateAsync(string brCode)
        {
            var bankType = await CSISContext.Gen_Bank_Name.AsNoTracking()
                .Where(b => b.BrCode == brCode).Select(b => (int?)b.Bank_Type).FirstOrDefaultAsync();
            var state = new BusinessDayStateVM { Enforced = (bankType ?? 0).ToInstitutionType() == InstitutionType.ECS };
            var days = CSISContext.Business_Day.AsNoTracking().Where(d => d.BrCode == brCode && !d.Calendar_Delete);

            var open = await days.Where(d => d.Calendar_Status == "B").OrderBy(d => d.Calendar_Date)
                .Select(d => d.Calendar_Date).Take(2).ToListAsync();
            if (open.Count > 0)
            {
                state.State = open.Count > 1 && state.Enforced ? DayState.Error : DayState.Open;
                state.OpenDate = open[0];
                return state;
            }

            var closed = await days.Where(d => d.Calendar_Status == "E").MaxAsync(d => (DateTime?)d.Calendar_Date);
            // R5: the day after the last closed one. Other societies keep the earliest unprocessed day, as login does.
            var after = state.Enforced && closed.HasValue ? closed.Value : DateTime.MinValue;
            var next = await days.Where(d => d.Calendar_Status == "N" && d.Calendar_Date > after)
                .MinAsync(d => (DateTime?)d.Calendar_Date);
            state.LastClosed = closed;
            state.NextDate = next;
            state.State = next == null ? DayState.NoCalendar : DayState.Closed;
            if (next == null) return state;

            if (closed.HasValue)
                state.Holidays = await days.Where(d => d.Calendar_Status == "H" && d.Calendar_Date > closed && d.Calendar_Date < next)
                    .OrderBy(d => d.Calendar_Date).Select(d => d.Calendar_Date).ToListAsync();
            var year = await OpenYearAsync(brCode, next.Value);
            state.YearFrom = year?.From_Date;
            state.YearTo = year?.To_Date;
            return state;
        }

        private Task<Fin_Yr_Master?> OpenYearAsync(string brCode, DateTime day) =>
            CSISContext.Fin_Yr_Master.AsNoTracking().FirstOrDefaultAsync(y => y.BrCode == brCode && !y.Yr_closed &&
                y.From_Date <= day && y.To_Date >= day);

        /// <summary>
        /// Opens the next working day (N to B). When a day is already open it is returned unchanged, so two Admins
        /// clicking together both see the same day.
        /// </summary>
        public async Task<DateTime> DayBeginProcess(string brCode, DateTime confirmed, decimal userId)
        {
            await using var transaction = await CSISContext.Database.BeginTransactionAsync();
            await new MemberDepositPaymentRepository(CSISContext).LockAsync(brCode);
            var state = await GetDayStateAsync(brCode);
            if (state.State == DayState.Error)
                throw new BusinessDayException("More than one business day is open for this branch. Contact support.");
            if (state.OpenDate is { } open) return open;
            if (state.NextDate is not { } day)
                throw new BusinessDayException("The calendar has no further working day. Create the next financial year first.");
            if (day.Date != confirmed.Date)
                throw new BusinessDayException($"The next business day is {day:dd-MM-yyyy}. Reload the page and confirm it.");
            if (await OpenYearAsync(brCode, day) == null)
                throw new BusinessDayException($"No open financial year covers {day:dd-MM-yyyy}. Create the financial year first.");

            var changed = await CSISContext.Business_Day
                .Where(d => d.BrCode == brCode && !d.Calendar_Delete && d.Calendar_Date == day && d.Calendar_Status == "N")
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Calendar_Status, "B"));
            if (changed != 1)
                throw new BusinessDayException($"The calendar has {changed} entries for {day:dd-MM-yyyy}. Contact support.");
            await LogDayAsync(brCode, day, 'B', userId);
            await transaction.CommitAsync();
            return day;
        }

        /// <summary>Records who began (B) or ended (E) a day. Skipped where 46-day-begin-process.sql has not been run.</summary>
        public async Task LogDayAsync(string brCode, DateTime day, char action, decimal userId)
        {
            var installed = await CSISContext.Database
                .SqlQueryRaw<bool>("select to_regclass('business_day_log') is not null as \"Value\"").SingleAsync();
            if (!installed) return;
            var date = DateOnly.FromDateTime(day);
            var code = action.ToString();
            await CSISContext.Database.ExecuteSqlInterpolatedAsync(
                $"insert into business_day_log (brcode, calendar_date, action, usr_id) values ({brCode}, {date}, {code}, {userId})");
        }

        public  async Task<List<decimal>> GetFixedDepositIdForInterestCalculation(string tdSchemeType, DateTime toDate, string brCode)
        {
            List<decimal> tdIdList = new();
            try
            {
                var result = await (from td in CSISContext.TermDeposit_Master
                                      join scheme in CSISContext.TermDeposit_Schemes
                                          on td.TDScheme_Id equals scheme.TDScheme_Id
                                      join member in CSISContext.TermDeposit_Members
                                          on td.TD_Id equals member.TD_Id
                                      where td.TD_Delete == false
                                          && td.AccountClosed == false
                                          && member.TDMem_Delete == false
                                          && td.ValueDate.Day == toDate.Day
                                          && scheme.TDSchemeType == tdSchemeType
                                          && td.BrCode == brCode
                                      orderby td.TD_Id
                                      select td.TD_Id).ToListAsync();
                if (result != null && result.Any() ) tdIdList = result.ToList();
                
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                tdIdList = new();
            }
            return tdIdList;
        }
        public async Task<bool> CreateNewCalendar(DateTime lastDate, decimal yrId, decimal createdBy, string brCode)
        {
            bool result = false;
            DateTime currentDate = lastDate.AddDays(1);
            DateTime endDate = currentDate.AddYears(1);
            endDate = endDate.AddDays(-1);
            string status = "";
            List<Business_Day > days = new List<Business_Day>();

            try
            {
                decimal maxId = await CSISContext.Business_Day.AnyAsync()
                    ? await CSISContext.Business_Day.Where(x=> x.BrCode == brCode) .MaxAsync(sh => sh.Calendar_Id)
                    : 0;
                if(maxId == 0)
                {
                    string newMaxId = brCode + "0000001";
                    decimal.TryParse(newMaxId, out maxId);
                }
                maxId++;
                while (currentDate <= endDate)
                {
                    status = "N";
                    if(currentDate.DayOfWeek == DayOfWeek.Sunday) { status = "H";  }
                    if (IsSecondOrFourthSaturdays(currentDate)) { status = "H"; }
                    maxId++;
                    Business_Day businessDay = new()
                    {
                        Calendar_Id = maxId,
                        Calendar_Date = currentDate,
                        Calendar_Status = status,
                        Calendar_Delete = false,
                        Usr_Id = createdBy,
                        Yr_Id = yrId,
                        BrCode = brCode
                    };
                    
                    days.Add(businessDay);
                    currentDate = currentDate.AddDays(1);
                }
                await CSISContext.Business_Day.AddRangeAsync(days);
                await CSISContext.SaveChangesAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                Console.WriteLine (ex.ToString());
            }
            return result;
        }
        private bool IsSecondOrFourthSaturdays(DateTime currentDate)
        {
            bool result = false;
            List<DateTime> saturdayList = new List<DateTime>();
            int month = currentDate.Month ;

            // Start from the first day of the month
            DateTime date = new DateTime(currentDate.Year, currentDate.Month, 1);

            // Loop through the month
            while (date.Month == month)
            {
                if (date.DayOfWeek == DayOfWeek.Saturday )
                {
                    saturdayList.Add(date);
                }
                date = date.AddDays(1);
            }
            if (saturdayList[1].DayOfWeek == DayOfWeek.Saturday || saturdayList[3].DayOfWeek == DayOfWeek.Saturday )
            {
                if(currentDate == saturdayList[1].Date || currentDate == saturdayList[3].Date)
                {
                    return true;
                }
            }
            // Return 2nd and 4th Saturday
            //return (saturdayList[1], saturdayList[3]); // Index 1 = 2nd Saturday, Index 3 = 4th Saturday
            return result;
        }
    }
}
