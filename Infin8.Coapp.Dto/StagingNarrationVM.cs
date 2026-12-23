namespace Infin8.Coapp.Dto
{
    /// <summary>The Maker's narration for one line of an initiated voucher; blank restores the default (specs/ecs-extension/45).</summary>
    public class StagingNarrationVM
    {
        public const int MaxLength = 100;   // fin_voucher_trn.voc_narr
        public decimal Staging_Id { get; set; }
        public decimal Detail_Id { get; set; }
        public string? Narration { get; set; }
    }
}
