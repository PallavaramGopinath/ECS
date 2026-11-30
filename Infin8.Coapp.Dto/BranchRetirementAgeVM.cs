using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Dto
{
    public class BranchRetirementAgeVM
    {
        [Required(ErrorMessage = "Enter the retirement age in months.")]
        [Range(1, int.MaxValue, ErrorMessage = "Retirement age must be a positive whole number of months.")]
        public int? Months { get; set; }
    }
}
