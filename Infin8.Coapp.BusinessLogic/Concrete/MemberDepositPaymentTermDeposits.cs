using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class MemberDepositPaymentHandler
{
    private async Task AddTermDepositsAsync(MemberDepositPaymentVM result, string branch, decimal stageId, decimal excessFdInterestLedger)
    {
        var data = await Repository.GetTermDepositsAsync(result.MemberId, branch, result.Date);
        if (data.Accounts.Count == 0) return;
        var ids = data.Accounts.Select(td => td.Account.TD_Id);
        var book = await work.DepositInterest.ReadAsync(branch, result.Date, ids.ToArray());
        var pledged = await work.EcsRdRefund.GetLienedTdIdsAsync(ids, branch);
        pledged.UnionWith(data.LienIds);
        var rds = data.Schemes.Any(s => s.TDSchemeType == "R")
            ? (await rdRefund.GetRdPreviewAsync(result.MemberId, branch, result.Date, stageId)).Lines
            : [];
        var rows = data.Rows.ToLookup(t => t.TD_Id);
        foreach (var entry in data.Accounts)
        {
            var td = entry.Account;
            var name = $"Term deposit {td.TD_No ?? td.TD_Id.ToString()}";
            if (entry.Holders != 1 || !entry.IsHolder || pledged.Contains(td.TD_Id))
            {
                result.Blockers.Add($"{name}: complete the separate closure or release for this joint or pledged account.");
                continue;
            }
            var scheme = data.Schemes.Find(s => s.TDScheme_Id == td.TDScheme_Id);
            if (scheme == null || data.FutureAccountIds.Contains(td.TD_Id) || td.ValueDate.Date > result.Date)
            {
                result.Blockers.Add($"{name}: review the scheme and transaction dates before cancellation.");
                continue;
            }
            var history = rows[td.TD_Id].ToList();
            var received = Money(history.Sum(t => t.DepositReceiptAmount));
            var principal = received - Money(history.Sum(t => t.DepositPaidAmount));
            var calculated = Money(history.Sum(t => t.InterestCalculatedAmount));
            var paid = Money(history.Sum(t => t.InterestPaidAmount));
            if (history.Count == 0 || principal < 0 || received < principal || (scheme.TDSchemeType is "F" or "C" && received != Money(td.DepositAmount)))
            {
                result.Blockers.Add($"{name}: reconcile the posted principal with the deposit master.");
                continue;
            }

            var through = result.Date;
            decimal? earned;
            decimal penalBooked = 0, penalFresh = 0;
            switch (scheme.TDSchemeType)
            {
                case "R":
                    var rd = rds.Find(item => item.TD_Id == td.TD_Id);
                    if (rd == null || rd.Block != null)
                    {
                        result.Blockers.Add(rd?.Block ?? $"{name}: use the existing recurring deposit closure first.");
                        continue;
                    }
                    earned = Money(rd.Interest + rd.PriorPaid);
                    through = rd.InterestAppliedDate.Date;
                    penalBooked = Money(rd.PenalArrear);
                    penalFresh = Money(rd.PenalCurrent);
                    break;
                case "F":
                case "C":
                    through = td.MaturityDate.Date < result.Date ? td.MaturityDate.Date : result.Date;
                    var rule = book.Rules.GetValueOrDefault(td.TD_Id)?.Method;
                    if (rule == "review" || (td.CompoundFrequency == 1 && rule == null))
                    {
                        result.Blockers.Add($"{name}: reconcile the deposit contract first.");
                        continue;
                    }
                    earned = FixedDepositInterest(td, data, through, out _, rule);
                    break;
                case "S":
                    var rate = data.Rates.LastOrDefault(r => r.TDScheme_Id == td.TDScheme_Id);
                    var from = history.Max(t => t.InterestAppliedDate)?.Date ?? td.ValueDate.Date;
                    earned = rate is { Roi: >= 0 }
                        ? calculated + Money(principal * (decimal)rate.Roi * Math.Max(0, (through - from).Days) / 36500)
                        : null;
                    break;
                default:
                    earned = null;
                    break;
            }
            if (!earned.HasValue || earned < 0)
            {
                result.Blockers.Add($"{name}: the applicable interest or closure rule is missing or invalid.");
                continue;
            }

            var booked = calculated - paid;
            var fresh = earned.Value - calculated;
            if (principal > 0)
                result.Lines.Add(new(MemberSettlementKind.TermPrincipal, td.TD_Id, scheme.Led_Id, name + " principal", false, principal));
            if (booked + fresh != 0)
            {
                bool recover = booked + fresh < 0;
                var ledger = recover && (scheme.TDSchemeType is "F" or "C") ? excessFdInterestLedger : scheme.IntLed_Id;
                result.Lines.Add(new(recover ? MemberSettlementKind.TermInterestRecovery : MemberSettlementKind.TermInterest,
                    td.TD_Id, ledger, name + (recover ? " excess interest recovery" : " interest"), recover,
                    recover ? -booked : booked, recover ? -fresh : fresh, InterestThrough: through));
            }
            else if (fresh != 0)
            {
                // Reconcile interest already paid against a different amount calculated before cancellation.
                result.Lines.Add(new(MemberSettlementKind.TermInterest, td.TD_Id, scheme.IntLed_Id,
                    name + " interest adjustment", false, booked, fresh, InterestThrough: through));
            }
            if (penalBooked + penalFresh > 0)
                result.Lines.Add(new(MemberSettlementKind.TermPenal, td.TD_Id, scheme.PiLed_Id, name + " penal interest",
                    true, penalBooked, penalFresh));
            result.TermDepositIds.Add(td.TD_Id);
        }
    }

    internal static decimal? FixedDepositInterest(TermDeposit_Master td, MemberSettlementTermData data, DateTime through, out double appliedRate, string? rule = null)
    {
        appliedRate = td.RateOfInterest;
        if (through >= td.MaturityDate.Date)
            return Money(td.MaturityAmount - td.DepositAmount);
        if (through == td.ValueDate.Date) return 0;

        var calculator = new UtilityHandler();
        int days = (through - td.ValueDate.Date).Days;
        int months = calculator.GetMonthsBetweenDates(td.ValueDate.Date, through);
        int band = days < 365 ? days : months;
        var periodType = days < 365 ? "D" : "M";
        var rate = data.Rates.LastOrDefault(r => r.TDScheme_Id == td.TDScheme_Id
            && r.Wef.Date <= td.ValueDate.Date && r.PeriodType == periodType && r.PeriodBegin <= band && band <= r.PeriodEnd);
        var deduction = data.Foreclosure.LastOrDefault();
        if (rate == null || deduction == null || rate.Roi < 0 || deduction.TDfc_Roi < 0) return null;

        appliedRate = Math.Max(0, rate.Roi - deduction.TDfc_Roi);
        if (td.PeriodInMonths > 0 && td.InterestPayableFrequency is 0 or 13)
            return EcsDepositInterestCalculator.Cumulative((decimal)td.DepositAmount, (decimal)appliedRate,
                td.ValueDate, through, td.CompoundFrequency, rule == "legacy");
        if (periodType == "D")
            return Money(calculator.GetFDMaturityAmount(td.DepositAmount, td.ValueDate.Date, through, 0, days, appliedRate,
                td.InterestPayableFrequency, td.IsDiscountRate, 0));
        var lastFullMonth = calculator.AddMonthsForFD(td.ValueDate.Date, months);
        var full = calculator.GetFDMaturityAmount(td.DepositAmount, td.ValueDate.Date, through, months, 0, appliedRate,
            td.InterestPayableFrequency, td.IsDiscountRate, 0);
        var broken = calculator.GetFDMaturityAmount(td.DepositAmount, td.ValueDate.Date, through, 0,
            Math.Max(0, (through - lastFullMonth).Days), appliedRate, td.InterestPayableFrequency, td.IsDiscountRate, td.CompoundFrequency);
        return Money(full + broken);
    }

    private static List<TermDeposit_Trn> BuildTermDepositRows(MemberDepositPaymentVM settlement, decimal voucherId, decimal user, string branch)
    {
        var rows = new List<TermDeposit_Trn>();
        foreach (var group in settlement.Lines.Where(l => l.Kind is MemberSettlementKind.TermPrincipal
            or MemberSettlementKind.TermInterest or MemberSettlementKind.TermInterestRecovery or MemberSettlementKind.TermPenal)
            .GroupBy(l => l.AccountId))
        {
            var principal = group.SingleOrDefault(l => l.Kind == MemberSettlementKind.TermPrincipal);
            var interest = group.SingleOrDefault(l => l.Kind is MemberSettlementKind.TermInterest or MemberSettlementKind.TermInterestRecovery);
            var penal = group.SingleOrDefault(l => l.Kind == MemberSettlementKind.TermPenal);
            int sign = interest?.Recoverable == true ? -1 : 1;
            rows.Add(new TermDeposit_Trn
            {
                TD_Id = group.Key, Trn_Date = settlement.Date, LastPaymentDate = settlement.Date,
                DepositPaidAmount = (double)(principal?.Amount ?? 0),
                InterestCalculatedAmount = sign * (double)(interest?.Fresh ?? 0), InterestAppliedDate = interest?.InterestThrough,
                InterestPaidAmount = sign * (double)(interest?.Amount ?? 0),
                PenalCalculatedAmount = (double)(penal?.Fresh ?? 0), PenalReceivedAmount = (double)(penal?.Amount ?? 0),
                PenalAppliedDate = penal?.Fresh > 0 ? settlement.Date : null,
                Voc_Id = voucherId, Usr_Id = user, Yr_Id = settlement.YearId, BrCode = branch, Voc_Status = "V"
            });
        }
        return rows;
    }
}
