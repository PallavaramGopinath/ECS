namespace Infin8.Coapp.Dto
{
    public class rptMemberRegister
    {
        public decimal Mem_Id { get; set; }
        public string? MemberNo { get; set; }
        public string? PerNo { get; set; }
        public string? MemberName { get; set; }
        public string? Token_PersonNo { get; set; }
        public string? FatherName { get; set; }
        public DateTime? Dob { get; set; }
        public int Age { get; set; }
        public string? PreAdd1 { get; set; }
        public string? PreAdd2 { get; set; }
        public string? PreAdd3 { get; set; }
        public string? Area_Name { get; set; }
        public DateTime? Trn_Date { get; set; }
        public double Rpt_Amt { get; set; }
        public double Pmt_Amt { get; set; }
        public double Bal_Amt { get; set; }
        public double IntCalc_Amt { get; set; }
        public DateTime? IntCalc_Date { get; set; }
        public double IntPaid_Amt { get; set; }
        public double Int_Bal { get; set; }
        public string? MobileNo { get; set; }
        public string? PANNo { get; set; }
        public string? AadharNo { get; set; }
        public string? SmartCardNo { get; set; }
        public string? MemberPhoto { get; set; }
        /// <summary>The photo's bytes, bound by MemberRegister.rdlc (Fields!PhotoImage). Filled for the RDLC print only.</summary>
        public byte[]? PhotoImage { get; set; }
        public DateTime? AdmissionDate { get; set; }
        public int MemberType { get; set; }
        public string? MemberTypeName { get; set; }
        public int MemberStatus { get; set; }
        public string? MemberStatusName { get; set; }
        public string? PrePin { get; set; }
        public string? NomineeName { get; set; }
        public string? NomineeRelationship { get; set; }

        /// <summary>A shallow copy, used to repeat a member's particulars on each of their transaction rows.</summary>
        public rptMemberRegister CopyParticulars() => (rptMemberRegister)MemberwiseClone();
    }

    /// <summary>One valid share-capital movement (mem_trn, Trn_Type 3) for the member register.</summary>
    public class MemberRegisterTrn
    {
        public decimal Mem_Id { get; set; }
        public DateTime Trn_Date { get; set; }
        public double Rpt_Amt { get; set; }
        public double Pmt_Amt { get; set; }
        public double IntCalc_Amt { get; set; }
        public DateTime? IntCalc_Date { get; set; }
        public double IntPaid_Amt { get; set; }
    }
}
