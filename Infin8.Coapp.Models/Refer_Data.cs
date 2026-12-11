
namespace Infin8.Coapp.Models
{
    using System.ComponentModel.DataAnnotations;

    public partial class Refer_Data
    {
        [Key]
        public decimal ReferId { get; set; }
        public int ReferType { get; set; }
        [Required(ErrorMessage = "Enter a reference name.")]
        [StringLength(50)]
        public string? ReferName { get; set; }
        [StringLength(255)]
        public string? ReferNotes { get; set; }
        public bool ReferFactoryRecovery { get; set; }
        public bool ReferDelete { get; set; }
        public string? BrCode { get; set; }
    }
}
