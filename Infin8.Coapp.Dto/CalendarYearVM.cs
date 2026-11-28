namespace Infin8.Coapp.Dto
{
    public class CalendarYearVM
    {
        public string BrCode { get; set; } = "";
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public decimal? YrId { get; set; }
        public int ExistingDays { get; set; }
        public int ExpectedDays { get; set; }
        public bool Created { get; set; }
        public string Message { get; set; } = "";
    }
}
