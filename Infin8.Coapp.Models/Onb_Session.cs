namespace Infin8.Coapp.Models
{
    using System.ComponentModel.DataAnnotations;
    using System.ComponentModel.DataAnnotations.Schema;

    /// <summary>Spec 37 §15.1: one onboarding session per society, holding the cut-over date C and position date P.</summary>
    public class Onb_Session
    {
        [Key]
        public decimal Onb_Id { get; set; }
        public string? BrCode { get; set; }
        public DateTime Cutover_Date { get; set; }
        public DateTime Position_Date { get; set; }
        public decimal Yr_Id { get; set; }
        public string Status { get; set; } = "INVITED";
        public decimal? Created_By { get; set; }
        public DateTime Created_At { get; set; }
        public decimal? Completed_By { get; set; }
        public DateTime? Completed_At { get; set; }
        public string? Decl_Name { get; set; }
        public string? Decl_Designation { get; set; }
        public DateTime? Decl_At { get; set; }
        [Column(TypeName = "jsonb")]
        public string? Rule_Overrides { get; set; }
    }
}
