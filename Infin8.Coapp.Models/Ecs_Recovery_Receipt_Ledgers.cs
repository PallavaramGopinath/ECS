namespace Infin8.Coapp.Models
{
    public class Ecs_Recovery_Receipt_Ledgers
    {
        public string BrCode { get; set; } = "";
        public decimal Voc_Id { get; set; }
        public string Receipt_Kind { get; set; } = "";
        public decimal Trn_Id { get; set; }
        public decimal Principal_Led_Id { get; set; }
        public decimal Interest_Led_Id { get; set; }
        public decimal Penal_Led_Id { get; set; }
    }
}
