namespace Infin8.Coapp.Models
{
    using System.ComponentModel.DataAnnotations.Schema;

    /// <summary>Spec 37 §15.1: one staged data row, its cells kept raw (as read) by column key.
    /// Key (Upload_Id, Sheet, Excel_Row), configured in CSISContext.</summary>
    public class Onb_Row
    {
        public decimal Upload_Id { get; set; }
        public string Sheet { get; set; } = "";
        public int Excel_Row { get; set; }
        public string? BrCode { get; set; }
        public string? Key_Text { get; set; }
        [Column(TypeName = "jsonb")]
        public string Data { get; set; } = "{}";
    }
}
