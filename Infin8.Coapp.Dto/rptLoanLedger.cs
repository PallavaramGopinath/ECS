namespace Infin8.Coapp.Dto
{
    public class rptLoanLedger
    {
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public List<InterestBalance>? Interest { get; set; }
        public decimal Trn_Id { get; set; }
        public decimal Mem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public string? Token_PersonNo { get; set; }
        public decimal Loan_Id { get; set; }
        public string? Loan_No { get; set; }
        public string? App_No { get; set; }
        public string? Res_No { get; set; }
        public DateTime? Res_Date { get; set; }
        public double San_Amt { get; set; }
        public int Prl_Prd { get; set; }
        public int Int_Prd { get; set; }
        public string? Reim_LNo { get; set; }
        public string? Reim_DvNo { get; set; }
        public string? Mort_SlNo { get; set; }
        public double Roi { get; set; }
        public double Pi { get; set; }
        public double Inst_Amt { get; set; }
        public string? Scheme_Name { get; set; }
        public DateTime Trn_Date { get; set; }
        public double Disb_Amt { get; set; }
        public double Prl_Dem { get; set; }
        public double PICalc_Amt { get; set; }
        public double IODCalc_Amt { get; set; }
        public double IntCalc_Amt { get; set; }
        public double PIColl_Amt { get; set; }
        public double IODColl_Amt { get; set; }
        public double IntColl_Amt { get; set; }
        public double PrlColl_Amt { get; set; }
        public double Prl_OS { get; set; }
        public double Prl_OD { get; set; }
        public double Int_Bal { get; set; }
        public double PI_Bal { get; set; }
        public double IOD_Bal { get; set; }
        public string? SRO_Name { get; set; }
        public string? Address { get; set; }
        public string? MobileNo { get; set; }
        public string? Trn_Status { get; set; }
        public string? PANNo { get; set; }
        public string? AadharNo { get; set; }
        public string? SmartCardNo { get; set; }
        public string? MemberPhoto { get; set; }
        public int Trn_SlNo { get; set; }
    }
}
