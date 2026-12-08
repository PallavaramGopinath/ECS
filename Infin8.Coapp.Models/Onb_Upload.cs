namespace Infin8.Coapp.Models
{
    using System.ComponentModel.DataAnnotations;
    using System.ComponentModel.DataAnnotations.Schema;

    /// <summary>Spec 37 §15.1: one row per workbook upload. Only the latest upload of a workbook is current.</summary>
    public class Onb_Upload
    {
        [Key]
        public decimal Upload_Id { get; set; }
        public decimal Onb_Id { get; set; }
        public string? BrCode { get; set; }
        public string Workbook { get; set; } = "";
        public string? Template_Version { get; set; }
        public string? File_Name { get; set; }
        public string? File_Sha256 { get; set; }
        public byte[]? File_Bytes { get; set; }
        /// <summary>JSON: per sheet, the column keys found and the headers not recognised.</summary>
        [Column(TypeName = "jsonb")]
        public string? Sheet_Columns { get; set; }
        public decimal? Uploaded_By { get; set; }
        public DateTime Uploaded_At { get; set; }
        public int Row_Count { get; set; }
        public int Error_Count { get; set; }
        public int Warning_Count { get; set; }
        public bool Is_Current { get; set; } = true;
    }
}
