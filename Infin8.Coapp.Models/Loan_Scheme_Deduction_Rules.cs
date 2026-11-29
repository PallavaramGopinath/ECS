using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace Infin8.Coapp.Models
{

    public partial class Loan_Scheme_Deduction_Rules
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Rule_Id { get; set; }
        public long Scheme_Id { get; set; }
        public long Deductable_Scheme_Id { get; set; }
        public bool Is_Active { get; set; }
        public decimal Usr_Id { get; set; }
        public decimal Yr_Id { get; set; }
        public string? BrCode { get; set; }
    }
}
