using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Dto
{
    public class DtoVoucher
    {
        public decimal Voc_Id { get; set; }
        public string? Voc_Rpt_No { get; set; }
        public string? Voc_Pmt_No { get; set; }
        public DateTime Voc_Date { get; set; }
        public bool IsCheckerApproved { get; set; }
        public int Voc_Type { get; set; }
        public string? GetTransactionTypeName() => Voc_Type switch
        {
            1 => "Loan Disbursement",
            2 => "Recovery Appropriation",
            5 => "Member Transaction",
            14 => "Loan Disbursement by ECS",
            40 => "Account Transaction",
            50 => "Employee Transaction",
            81 => "Fixed Deposit Payment by ECS",
            91 => "Recurring Deposit Payment by ECS",
            _ => null
        };
        public string? Voc_Narration { get; set; }
        public string? brCode { get; set; }
        public List<DtoVoucherTrn> Transactions { get; set; } = new();
        /// <summary>Why approval failed, when the failure carries a message meant for the Checker.</summary>
        public string? Message { get; set; }
    }
}
