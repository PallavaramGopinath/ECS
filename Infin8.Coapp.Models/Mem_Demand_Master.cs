using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace Infin8.Coapp.Models
{
    using System;

    public partial class Mem_Demand_Master
    {
        [Key]
        public decimal Demand_Id { get; set; }
        public string? Ecs41_Origin { get; set; }
        public long? Ecs41_Version { get; set; }
        public decimal? Ecs41_Replaces { get; set; }
        public string? Ecs41_Reason { get; set; }
        [Column(TypeName = "timestamp without time zone")]
        public DateTime? Ecs41_Changed_At { get; set; }
        public decimal? Ecs41_Changed_By { get; set; }
        public Nullable<System.DateTime> DemandDate { get; set; }
        public Nullable<System.DateTime> DemandCalculationDate { get; set; }
        public bool IsDemandUpdated { get; set; }
        public bool IsRecoveryAppropriated { get; set; }
        public bool IsRecoveryUpdated { get; set; }
        public Nullable<decimal> RecoveryUpdatedVoc_Id { get; set; }
        public bool DemandMaster_Delete { get; set; }
        public decimal Usr_Id { get; set; }
        public decimal Yr_Id { get; set; }
        public Nullable<System.DateTime> NextDemandDate { get; set; }
        public bool Demand_OE { get; set; }
        [Column("demand_closed")]
        public bool Is_Demand_Closed { get; set; }
        public int SocietyType { get; set; }
        public long Scheme_Id { get; set; }
        public string? BrCode { get; set; }
        public string? Voc_Status { get; set; } = "V";
    }
}
