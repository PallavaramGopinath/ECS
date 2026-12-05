namespace Infin8.Coapp.Dto
{
    public class rptDividendTDFWDWorking
    {
        public decimal PbleMaster_Id { get; set; }
        public int PbleType { get; set; }
        public decimal Mem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public string? TokenNo { get; set; }
        public DateTime? Trn_Date { get; set; }
        public int Receipt_Amount { get; set; }
        public double Payment_Amount { get; set; }
        public double Closing_Balance { get; set; }
        public int NoOfDays { get; set; }
        public int Interest_Amount { get; set; }
    }
}
