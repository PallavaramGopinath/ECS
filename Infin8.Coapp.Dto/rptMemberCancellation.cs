namespace Infin8.Coapp.Dto
{
    public class rptMemberCancellation
    {
        public decimal Mem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public string? Token_PersonNo { get; set; }
        public string? Fvb_Cheque_No { get; set; }
        public DateTime? Fvb_Cheque_Date { get; set; }
        public double Voc_Rpt { get; set; }
        public double Voc_Pmt { get; set; }
        public string? Led_Name { get; set; }

        // Filled by GetMemberCancellationVouchersAsync only (Print PDF / Download Excel); the RDLC does not use them.
        public decimal Voc_Id { get; set; }
        public string? Voc_No { get; set; }
        public DateTime? Voc_Date { get; set; }
        public decimal Led_Id { get; set; }
        public string? Status { get; set; }
        /// <summary>How the line settles the voucher: Cash, Bank or Suspense (member suspense creditor); null for the member's own lines.</summary>
        public string? Settlement { get; set; }
    }
}
