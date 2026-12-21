namespace Infin8.Coapp.Dto
{
    // A new row has no original ledger. A deletion has no replacement ledger.
    public record SuspenseMappingChange(decimal? OriginalLedgerId, decimal? LedgerId, int SuspenseType);
}
