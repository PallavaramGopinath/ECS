using Infin8.Coapp.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public interface ICalendarHandler
    {
        Task<CalendarYearVM> GetCalendarYearAsync(string brCode, DateTime fromDate);
        Task<CalendarYearVM> CreateCalendarYearAsync(string brCode, DateTime fromDate, decimal createdBy);
        Task<bool> VerifyDayBegin(string brCode);
        Task<DateTime> GetCurrentDate(string brCode);
        Task<int> UpdateCalendarStatus(DateTime currentDate, string brCode, string newStatus);
        Task<DayEndPreview> PreviewCloseAsync(DtoDayProcess process);
        Task<DayEndResult?> CompletedAsync(string branch, DateOnly day);
        Task<bool> DayEndProcess(DtoDayProcess dayProcess);
        Task<bool> CanBeginDay(string brCode);
        Task<BusinessDayStateVM> GetDayStateAsync(string brCode);
        Task<DateTime> DayBeginProcess(string brCode, DateTime confirmed, decimal userId);
        Task<List<decimal>> GetFixedDepositIdForInterestCalculation(string tdSchemeType, DateTime toDate,  string brCode);
    }
}
