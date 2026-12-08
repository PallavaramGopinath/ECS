namespace Infin8.Coapp.Models
{
    using System.ComponentModel.DataAnnotations;

    /// <summary>Spec 37 §15.1: the onboarding event log (session created, uploads, verify, commit, reopen).</summary>
    public class Onb_Audit
    {
        [Key]
        public decimal Audit_Id { get; set; }
        public decimal Onb_Id { get; set; }
        public string? BrCode { get; set; }
        public string Event { get; set; } = "";
        public string? Detail { get; set; }
        public decimal? Usr_Id { get; set; }
        public DateTime At { get; set; }
    }
}
