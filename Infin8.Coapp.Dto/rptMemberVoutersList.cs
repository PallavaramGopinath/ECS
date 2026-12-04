namespace Infin8.Coapp.Dto
{
    public  class rptMemberVoutersList
    {
        public decimal Mem_Id { get; set; }
        public int MemberType { get; set; }
        public string? memberTypeName { get; set; }
        public string? MemberNo { get; set; }
        public int Gender { get; set; }
        public string? GenderName { get; set; }
        public string? PerNo { get; set; }
        public string? Token_PersonNo { get; set; }
        public string? MemberName { get; set; }
        public string? FatherName { get; set; }
        public int memberStatus { get; set; }
        public DateTime? Admissiondate { get; set; }
        public DateTime? Dob { get; set; }
        public string? MobileNo { get; set; }
        public string? PreAdd1 { get; set; }
        public string? PreAdd2 { get; set; }
        public string? PreAdd3 { get; set; }
        public string? PrePin { get; set; }
        public string? AreaName { get; set; }
        public string? Address { get; set; }
        public string? SBAccountNo { get; set; }
        public string? BankName { get; set; }
        public string? IFSCCode { get; set; }
        public string? GPF_No { get; set; }
        public string? PANNo { get; set; }
        public string? SmartCardNo { get; set; }
        public string? AadharNo { get; set; }
        public string? Caste { get; set; }
        public string? Community { get; set; }
        /// <summary>Share capital balance as on the list date (voters list only).</summary>
        public double ShareCapital { get; set; }
    }
}
