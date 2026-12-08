namespace Infin8.Coapp.Models
{

    /// <summary>Spec 37 §12, §14: one validation issue. Severity "E" blocks, "W" must be acknowledged before commit.</summary>
    /// <remarks>Key (Onb_Id, Issue_No), configured in CSISContext; the issues are rewritten on every validation.</remarks>
    public class Onb_Issue
    {
        public decimal Onb_Id { get; set; }
        public int Issue_No { get; set; }
        public decimal? Upload_Id { get; set; }
        public string? BrCode { get; set; }
        public string? Workbook { get; set; }
        public string? Sheet { get; set; }
        public int? Excel_Row { get; set; }
        public string? Column_Name { get; set; }
        public string? Masked_Value { get; set; }
        public string Severity { get; set; } = "E";
        public string Issue_Code { get; set; } = "";
        public string Message { get; set; } = "";
        public string? How_To_Fix { get; set; }
        public decimal? Ack_By { get; set; }
        public DateTime? Ack_At { get; set; }
    }
}
