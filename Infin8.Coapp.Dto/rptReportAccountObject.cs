using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Dto
{
    public  class rptReportAccountObject
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string? FromDateString { get; set; }
        public string? ToDateString { get; set; }
        public decimal YrId { get; set; }
        public int ReportId { get; set; }
        public List<decimal>? LedgerList { get; set; }
        public string? BrCode { get; set; }
        public bool ShowPreviousYear { get; set; } = true;
        public bool ShowZeroBalanceLedgers { get; set; } = true;
        public bool GroupsOnly { get; set; }
        public decimal Mem_Id { get; set; }
        public decimal Pay_Id { get; set; }
    }
}
