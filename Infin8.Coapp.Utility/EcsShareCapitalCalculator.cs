using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Utility;

public class EcsShareCapitalException(string message) : InvalidOperationException(message);

/// <summary>DB-free rule shared by ECS sanction and disbursement (spec 38).</summary>
public static class EcsShareCapitalCalculator
{
    public static double Money(double value)
    {
        if (!double.IsFinite(value)) throw new EcsShareCapitalException("Share-capital amounts must be finite numbers.");
        try { return (double)Math.Round((decimal)value, 2, MidpointRounding.AwayFromZero); }
        catch (OverflowException) { throw new EcsShareCapitalException("Share-capital amounts exceed the supported monetary range."); }
    }

    public static void Calculate(EcsShareCapitalCalculationVM value)
    {
        if (value.RuleVersion is not (1 or 2 or 3)) throw new EcsShareCapitalException("Unsupported share-capital rule. Modify and save the sanction again.");
        if (!double.IsFinite(value.Percentage) || value.Percentage < 0 || value.Percentage > 100)
            throw new EcsShareCapitalException("The mapped share-capital percentage must be between 0 and 100.");
        if (value.MatchShareCapital is < 1 or > 3)
            throw new EcsShareCapitalException("Correct the scheme's share-capital matching mode before sanctioning.");
        value.CurrentLoanAmount = Money(value.CurrentLoanAmount);
        if (value.CurrentLoanAmount <= 0) throw new EcsShareCapitalException("Loan amount must be greater than zero.");
        value.MemberHeldCapital = Money(value.MemberHeldCapital);
        value.SuretyHeldCapital = Money(value.SuretyHeldCapital);
        if (value.MemberHeldCapital < 0 || (value.CurrentSchemeSelected && value.MatchShareCapital == 1 && value.SuretyHeldCapital < 0))
            throw new EcsShareCapitalException("A member or matching surety has negative held share capital. Review the share ledger before saving.");
        foreach (var loan in value.Loans)
        {
            loan.PrincipalOutstanding = Math.Max(0, Money(loan.PrincipalOutstanding));
            if (loan.IsClosed && loan.PrincipalOutstanding > 0)
                throw new EcsShareCapitalException($"Closed loan {loan.LoanNo ?? loan.LoanId.ToString()} has positive principal outstanding. Review the loan account before sanctioning.");
            loan.PrincipalRecovery = value.RuleVersion >= 2 ? Money(loan.PrincipalRecovery) : 0;
            if (loan.PrincipalRecovery < 0 || loan.PrincipalRecovery > loan.PrincipalOutstanding)
                throw new EcsShareCapitalException($"Principal recovery for loan {loan.LoanNo ?? loan.LoanId.ToString()} must be between zero and its posted principal outstanding.");
            loan.RemainingPrincipal = Money(loan.PrincipalOutstanding - loan.PrincipalRecovery);
        }
        value.SelectedPrincipalBeforeRecovery = Money(value.Loans.Sum(l => l.PrincipalOutstanding));
        value.PrincipalRecoveredFromProceeds = Money(value.Loans.Sum(l => l.PrincipalRecovery));
        value.SelectedPrincipalOutstanding = Money(value.Loans.Sum(l => l.RemainingPrincipal));
        value.NoMatchingReason = !value.CurrentSchemeSelected ? "This loan purpose is excluded from share-capital recovery."
            : value.MatchShareCapital == 3 ? "This scheme does not require share-capital matching." : null;
        value.QualifyingBase = value.NoMatchingReason == null ? Money(value.SelectedPrincipalOutstanding + value.CurrentLoanAmount) : 0;
        var raw = (decimal)value.QualifyingBase * (decimal)value.Percentage / 100m;
        value.RawRequirement = (double)raw;
        value.RequiredCapital = (double)(10m * Math.Round(raw / 10m, 0, MidpointRounding.AwayFromZero));
        value.MemberShortfall = 0;
        value.SuretyShortfall = 0;
        if (value.NoMatchingReason == null)
        {
            value.MemberShortfall = Math.Max(0, Money(value.RequiredCapital - value.MemberHeldCapital));
            if (value.MatchShareCapital == 1)
            {
                if (value.SuretyId <= 0 || value.SuretyId == value.MemberId)
                    throw new EcsShareCapitalException("Share-capital matching requires a valid, different registered surety of this branch.");
                value.SuretyShortfall = Math.Max(0, Money(value.RequiredCapital - value.SuretyHeldCapital));
            }
        }
        value.MemberRecoveryAmount = value.MemberShortfall;
        value.SuretyRecoveryAmount = value.SuretyShortfall;
        if (value.RuleVersion < 3) return;
        if (value.RecoveryChoices == null || value.RecoveryChoices.Any(c => c == null || c.Status is not ("MS" or "SS")
                || !double.IsFinite(c.Amount) || c.Amount < 0)
            || value.RecoveryChoices.Select(c => c.Status).Distinct().Count() != value.RecoveryChoices.Count)
            throw new EcsShareCapitalException("Share-capital choices must contain unique MS/SS entries with non-negative amounts.");
        foreach (var choice in value.RecoveryChoices)
        {
            choice.Amount = Money(choice.Amount);
            // Both parties may enhance their applicable deduction. Retain the calculated
            // shortfall separately; save/disbursement also enforce positive net proceeds.
            bool applicable = value.NoMatchingReason == null && (choice.Status == "MS" || value.MatchShareCapital == 1);
            var maximum = applicable ? value.CurrentLoanAmount : 0;
            if (choice.Amount > maximum)
                throw new EcsShareCapitalException(applicable
                    ? $"{choice.Status} share-capital recovery cannot exceed the gross loan amount of {maximum:N2}. Review the deduction."
                    : $"{choice.Status} share-capital recovery is not applicable to this scheme.");
            if (choice.Status == "MS") value.MemberRecoveryAmount = choice.Amount;
            else value.SuretyRecoveryAmount = choice.Amount;
        }
        value.RecoveryChoices = value.RecoveryChoices.OrderBy(c => c.Status).ToList();
    }

    public static List<string> ValidateRows(EcsShareCapitalCalculationVM calculation, IEnumerable<DeductableLoanRowVM> submitted)
    {
        var rows = submitted.ToList();
        var errors = new List<string>();
        foreach (var row in rows)
        {
            if (!double.IsFinite(row.Outstanding) || !double.IsFinite(row.CalcAmount) || row.Outstanding < 0 || row.CalcAmount < 0)
                errors.Add("Recoverable amounts must be finite, non-negative amounts.");
            if (row.Led_Id == calculation.ShareCapitalLedgerId && row.Status is not ("MS" or "SS"))
                errors.Add("Use the calculated MS/SS rows for the share-capital ledger. Manual or unrelated share-ledger deductions are not allowed.");
        }
        foreach (var status in new[] { "MS", "SS" })
        {
            var amount = calculation.RuleVersion >= 3
                ? (status == "MS" ? calculation.MemberRecoveryAmount : calculation.SuretyRecoveryAmount)
                : (status == "MS" ? calculation.MemberShortfall : calculation.SuretyShortfall);
            var memberId = status == "MS" ? calculation.MemberId : calculation.SuretyId;
            var matches = rows.Where(r => r.Status == status).ToList();
            if (amount <= 0)
            {
                if (matches.Count > 0) errors.Add($"{status} is not applicable. Get recoverables again.");
                continue;
            }
            if (matches.Count != 1)
            {
                errors.Add($"Exactly one calculated {status} deduction of {amount:N2} is required. Get recoverables again.");
                continue;
            }
            var row = matches[0];
            if (row.IsManual || row.Mem_Id != memberId || row.Led_Id != calculation.ShareCapitalLedgerId
                || row.Loan_Id > 0 || row.DM_Id != 0 || row.CalcAmount != 0
                || !double.IsFinite(row.Outstanding) || Money(row.Outstanding) != amount)
                errors.Add($"The {status} deduction does not match the reviewed recovery choice. Get recoverables again.");
        }
        return errors;
    }
}
