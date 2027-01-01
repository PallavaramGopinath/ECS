using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public interface ICalendarRepository
    {
        Task<Infin8.Coapp.Dto.CalendarYearVM> GetCalendarYearAsync(string brCode, DateTime fromDate);
        Task<Infin8.Coapp.Dto.CalendarYearVM> CreateCalendarYearAsync(string brCode, DateTime fromDate, decimal createdBy);
        Task<bool> CreateNewCalendar(DateTime lastDate, decimal yrId, decimal createdBy, string brCode);
        Task<bool> VerifyDayBegin(string brCode);
        Task<DateTime> GetCurrentDate(string brCode);
        Task<int> UpdateCalendarStatus(DateTime currentDate,string brCode,string newStatus);
        Task<bool> DayEndProcess(string brCode);
        Task<bool> CanBeginDay(string brCode);
        Task<Infin8.Coapp.Dto.BusinessDayStateVM> GetDayStateAsync(string brCode);
        Task<DateTime> DayBeginProcess(string brCode, DateTime confirmed, decimal userId);
        Task LogDayAsync(string brCode, DateTime day, char action, decimal userId);
        Task<List<decimal>> GetFixedDepositIdForInterestCalculation(string tdSchemeType, DateTime toDate, string brCode);
    }
}
