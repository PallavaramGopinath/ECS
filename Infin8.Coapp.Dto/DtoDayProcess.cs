using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Dto
{
    public class DtoDayProcess
    {
        public DateTime ProcessDate { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string? BrCode { get; set; }
        public decimal Created_By { get; set; }
        public decimal YrId { get; set; }
        public string? Confirmation { get; set; }
        public DayEndResult? Completion { get; set; }
        public string? Message { get; set; }
    }

    public sealed record DayEndFacts(string Branch, DateTime Day, decimal Year, decimal Operator,
        DateTime Through, bool MonthEnd, bool YearEnd, DateTime? Due, decimal? Preliminary, long? Version,
        decimal CalendarId, string CalendarRevision, decimal? DueYear);
    public sealed record DayEndPreview(DayEndFacts? Facts, string? Confirmation, DayEndResult? Completed);
    public sealed record DayEndResult(string Branch, DateOnly Day, decimal Year, decimal Operator,
        DateOnly Cutoff, DateTime CompletedAt, string Outcome, long Accounts, decimal Payable, decimal Receivable,
        decimal? Replaced, decimal? Final, DateOnly? Due, DateOnly? Next, long Members, long Offices,
        decimal Gross, decimal Excluded, decimal Projected, decimal Salary, decimal? AnnualYear,
        string HeadCounts, string? YearReconciliation, decimal PayableOrdinary, decimal PayablePenal,
        decimal PayableCorrection, decimal ReceivableOrdinary, decimal ReceivablePenal, decimal ReceivableCorrection);
}
