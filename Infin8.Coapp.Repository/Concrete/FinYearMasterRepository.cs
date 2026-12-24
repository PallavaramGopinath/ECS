using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility.Enums;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class FinYearMasterRepository : Repository<Fin_Yr_Master>, IFinYearMasterRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public FinYearMasterRepository(DbContext context) : base(context)
        {
        }

        public async Task<bool> AddFinYearMasterAsync(Fin_Yr_Master finYrMaster)
        {
            bool result = false;
            try
            {
                decimal maxId = await CSISContext.Fin_Yr_Master.MaxAsync(x => x.Yr_Id);
                maxId++;
                finYrMaster.Yr_Id = maxId;
                await AddAsync(finYrMaster);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! New financial year not saved");
            }
            return result;
        }

        public async Task<Fin_Yr_Master> GetWorkingYear()
        {
            Fin_Yr_Master currentYear = new();
            var result = await CSISContext.Fin_Yr_Master
            .Where(f => f.Yr_Id == CSISContext.Fin_Yr_Master.Max(f2 => f2.Yr_Id))
            .FirstOrDefaultAsync();
            if (result != null && result.Yr_Id >0)
            {
                currentYear = result;
            }
            return currentYear;
        }

        public async Task<DayBeginInfo> GetDayBeginInfo(string brCode)
        {
            var calendar = await CSISContext.Business_Day.AsNoTracking()
                .Where(c => c.BrCode == brCode && !c.Calendar_Delete &&
                    (c.Calendar_Status == "B" || c.Calendar_Status == "N"))
                .OrderBy(c => c.Calendar_Status == "B" ? 0 : 1)
                .ThenBy(c => c.Calendar_Date)
                .Select(c => new { c.Calendar_Date, c.Calendar_Status })
                .FirstOrDefaultAsync();
            // Spec 46: with no day begun, an ECS session stays on the last closed day. The gate in Program.cs lets it reach
            // Day Begin and reports only. This also lets the Admin sign in after 31 March, before the next year exists.
            if (calendar?.Calendar_Status != "B" &&
                await CSISContext.Gen_Bank_Name.AnyAsync(b => b.BrCode == brCode && b.Bank_Type == (int)InstitutionType.ECS))
                calendar = await CSISContext.Business_Day.AsNoTracking()
                    .Where(c => c.BrCode == brCode && !c.Calendar_Delete && c.Calendar_Status == "E")
                    .OrderByDescending(c => c.Calendar_Date)
                    .Select(c => new { c.Calendar_Date, c.Calendar_Status })
                    .FirstOrDefaultAsync() ?? calendar;
            if (calendar == null)
                throw new InvalidOperationException($"No open or next business day exists for branch {brCode}.");

            var closed = calendar.Calendar_Status == "E";
            var year = await CSISContext.Fin_Yr_Master.AsNoTracking()
                .Where(x => x.BrCode == brCode && (closed || !x.Yr_closed) &&
                    x.From_Date <= calendar.Calendar_Date && x.To_Date >= calendar.Calendar_Date)
                .OrderByDescending(x => x.From_Date)
                .FirstOrDefaultAsync();
            if (year == null || year.From_Date == null || year.To_Date == null)
                throw new InvalidOperationException($"No financial year covers {calendar.Calendar_Date:yyyy-MM-dd} for branch {brCode}.");

            return new DayBeginInfo
            {
                YearId = year.Yr_Id,
                YearBeginningDate = year.From_Date.Value,
                YearEndDate = year.To_Date.Value,
                CurrentDate = calendar.Calendar_Date,
                CalendarStatus = calendar.Calendar_Status
            };
        }

        public async Task<List<Fin_Yr_Master>> GetFinancialYearList(string brCode)
        {
            List<Fin_Yr_Master> yrList = new();
            try
            {
                var result = await CSISContext.Fin_Yr_Master
                    .Where(x => x.BrCode == brCode )
                    .ToListAsync();
                if (result != null && result.Any()) 
                {
                    yrList = result.ToList();
                }
            }
            catch (Exception)
            {
                throw;
            }
            return yrList;
        }

        //public async Task<bool> EditFinYearMasterAsync(Fin_Yr_Master finYrMaster)
        //{
        //    bool result = false;
        //    try
        //    {
        //        finYrMaster.dele = true;
        //        await EditAsync(finLedger);
        //        result = true;
        //    }
        //    catch (Exception ex)
        //    {
        //        result = false;
        //        throw new InvalidOperationException(ex.Message + " Something went wrong! General ledger not deleted");
        //    }
        //    return result;
        //}
    }
}
