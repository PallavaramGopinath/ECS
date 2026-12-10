using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Npgsql;

namespace Infin8.Coapp.BusinessLogic;

/// <summary>One authoritative source/calculation path for preview, sanction save and disbursement.</summary>
public static class EcsLoanShareCapital
{
    public const string ChangedMessage = "Share-capital calculation has changed. Modify the sanction, review recoverables and save again before disbursement.";

    public static async Task<EcsShareCapitalCalculationVM> CalculateAsync(IUnitOfWork unit, decimal memberId,
        decimal suretyId, long schemeId, double loanAmount, DateTime date, string brCode,
        IEnumerable<EcsPrincipalRecoveryVM>? principalRecoveries = null,
        IEnumerable<EcsShareCapitalRecoveryChoiceVM>? recoveryChoices = null)
    {
        try
        {
            var repo = unit.EcsShareCapitalSetup;
            if (!await repo.IsEcsAsync(brCode)) throw new EcsShareCapitalException("ECS share-capital calculation is available only for ECS societies.");
            var day = await repo.GetBusinessDateAsync(brCode);
            if (day == null || day.Value.Date != date.Date)
                throw new EcsShareCapitalException("The session does not match the open branch business day. Log out and log in again.");
            var setup = await repo.GetSetupAsync(brCode);
            if (setup == null || setup.SCSetup_Delete || setup.Revision <= 0)
                throw new EcsShareCapitalException("Share-capital loan selection is not configured. Ask an Admin to review and save Administration / Products / ECS Share Capital Loan Selection.");
            var catalog = await repo.GetSchemeCatalogAsync(brCode);
            var current = catalog.SingleOrDefault(s => s.SchemeId == schemeId && s.IsAvailable)
                ?? throw new EcsShareCapitalException("Select an active ECS loan purpose of this branch.");
            var ids = (await repo.GetSelectionsAsync(brCode)).Where(s => s.IsSelected && !s.SCSelection_Delete)
                .Select(s => s.Scheme_Id).OrderBy(id => id).ToList();
            if (ids.Any(id => !catalog.Any(s => s.SchemeId == id && s.IsAvailable)))
                throw new EcsShareCapitalException("A selected loan purpose was deleted or reclassified. Ask an Admin to review and save share-capital setup again.");
            var mappings = await repo.GetMappingsAsync(brCode);
            if (mappings.Count != 1) throw new EcsShareCapitalException("Exactly one general mapping is required for this branch.");
            var map = mappings[0];
            var ledger = await repo.GetLedgerNameAsync(map.ShareCapital_Led_Id, brCode);
            if (map.ShareCapital_Led_Id <= 0 || ledger == null)
                throw new EcsShareCapitalException("Map an active share-capital ledger of this branch before sanctioning.");
            var member = await repo.GetOpenMemberAsync(memberId, brCode)
                ?? throw new EcsShareCapitalException("Select a valid open member of this branch.");
            bool matchesSurety = ids.Contains(schemeId) && current.MatchShareCapital == 1;
            if (matchesSurety && (suretyId <= 0 || suretyId == memberId || member.suretymem_id != suretyId
                    || await repo.GetOpenMemberAsync(suretyId, brCode) == null))
                throw new EcsShareCapitalException("Share-capital matching requires the member's valid, different registered surety of this branch. Reload the member and recoverables.");

            var loans = await repo.GetPrincipalLoansAsync(memberId, ids, date, brCode);
            var recoveries = (principalRecoveries ?? Array.Empty<EcsPrincipalRecoveryVM>()).ToList();
            if (recoveries.Any(r => r.LoanId <= 0 || !double.IsFinite(r.Amount) || r.Amount < 0)
                || recoveries.Select(r => r.LoanId).Distinct().Count() != recoveries.Count)
                throw new EcsShareCapitalException("Principal recoveries must contain unique loan ids and non-negative amounts.");
            foreach (var loan in loans)
            {
                loan.SchemeName = catalog.Single(s => s.SchemeId == loan.SchemeId).SchemeName;
                loan.PrincipalRecovery = recoveries.SingleOrDefault(r => r.LoanId == loan.LoanId)?.Amount ?? 0;
            }
            if (recoveryChoices?.Any(c => c == null) == true)
                throw new EcsShareCapitalException("Share-capital recovery choices cannot contain empty entries.");
            var value = new EcsShareCapitalCalculationVM
            {
                BrCode = brCode, BusinessDate = date.Date, SetupRevision = setup.Revision, SelectedSchemeIds = ids,
                CurrentSchemeId = schemeId, CurrentSchemeSelected = ids.Contains(schemeId), MatchShareCapital = current.MatchShareCapital,
                ShareCapitalLedgerId = map.ShareCapital_Led_Id, ShareCapitalLedgerName = ledger,
                Percentage = map.ShareCapitalPercentageOnLoanOS, MemberId = memberId, SuretyId = suretyId,
                CurrentLoanAmount = loanAmount, Loans = loans,
                RecoveryChoices = (recoveryChoices ?? []).Select(c => new EcsShareCapitalRecoveryChoiceVM { Status = c.Status, Amount = c.Amount }).ToList(),
                MemberHeldCapital = await unit.EcsLoanSanction.GetLedgerBalanceAsync(memberId, map.ShareCapital_Led_Id, date, brCode),
                SuretyHeldCapital = suretyId > 0
                    ? await unit.EcsLoanSanction.GetLedgerBalanceAsync(suretyId, map.ShareCapital_Led_Id, date, brCode) : 0
            };
            EcsShareCapitalCalculator.Calculate(value);
            // Zero/overcollected accounts do not contribute to the qualifying principal list.
            value.Loans = value.Loans.Where(l => l.PrincipalOutstanding > 0).ToList();
            value.InputFingerprint = Fingerprint(value);
            return value;
        }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: "42P01" or "42703" })
        {
            throw new EcsShareCapitalException("Share-capital schema is unavailable. Apply 38-sharecapital-on-ecs-loans.sql to this database and reload.");
        }
    }

    public static string Fingerprint(EcsShareCapitalCalculationVM value)
    {
        // Business date is retained for audit. A date change alone does not alter a
        // principal/share calculation; existing recovery-interest staleness checks still apply.
        var date = value.BusinessDate;
        var previous = value.InputFingerprint;
        try
        {
            value.BusinessDate = default;
            value.InputFingerprint = "";
            var node = JsonSerializer.SerializeToNode(value)!.AsObject();
            if (value.RuleVersion < 3)
            {
                node.Remove(nameof(value.RecoveryChoices));
                node.Remove(nameof(value.MemberRecoveryAmount));
                node.Remove(nameof(value.SuretyRecoveryAmount));
            }
            if (value.RuleVersion == 1)
            {
                // Preserve the exact v1 JSON shape for historical saved calculations/reprints.
                node.Remove(nameof(value.SelectedPrincipalBeforeRecovery));
                node.Remove(nameof(value.PrincipalRecoveredFromProceeds));
                foreach (var loan in node[nameof(value.Loans)]!.AsArray())
                {
                    loan!.AsObject().Remove(nameof(EcsShareCapitalLoanVM.PrincipalRecovery));
                    loan.AsObject().Remove(nameof(EcsShareCapitalLoanVM.RemainingPrincipal));
                }
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(node.ToJsonString())));
        }
        finally { value.BusinessDate = date; value.InputFingerprint = previous; }
    }

    public static EcsShareCapitalCalculationVM? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var value = JsonSerializer.Deserialize<EcsShareCapitalCalculationVM>(json);
            return value?.RuleVersion is 1 or 2 or 3 && value.Loans != null && value.SelectedSchemeIds != null && value.RecoveryChoices != null
                && value.InputFingerprint == Fingerprint(value) ? value : null;
        }
        catch (JsonException) { return null; }
    }
}
