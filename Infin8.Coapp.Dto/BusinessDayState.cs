namespace Infin8.Coapp.Dto
{
    public enum DayState { Open, Closed, NoCalendar, Error }

    /// <summary>Spec 46 §3.2: where a branch stands between Day Begin and Day End, read live from business_day.</summary>
    public class BusinessDayStateVM
    {
        public DayState State { get; set; }

        /// <summary>True for an ECS society: nothing can be transacted unless the state is Open. Others are not gated.</summary>
        public bool Enforced { get; set; }
        public DateTime? OpenDate { get; set; }
        public DateTime? LastClosed { get; set; }
        public DateTime? NextDate { get; set; }
        public List<DateTime> Holidays { get; set; } = new();
        public DateTime? YearFrom { get; set; }
        public DateTime? YearTo { get; set; }

        public bool IsBlocked => Enforced && State != DayState.Open;

        /// <summary>The business date a new session gets: the open day, else the last closed day (so reports default to it).</summary>
        public DateTime? SessionDate => OpenDate ?? LastClosed ?? NextDate;
    }

    public class DayBeginRequest
    {
        /// <summary>The date the Admin saw and confirmed.</summary>
        public DateTime Date { get; set; }
    }
}
