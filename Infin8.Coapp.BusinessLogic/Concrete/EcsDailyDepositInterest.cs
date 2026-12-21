using System.Text.Json;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public sealed record DepositAccrual(DateOnly Start, DateOnly End, DateOnly Anchor, DateOnly Due,
    decimal Exact, decimal Target, decimal Amount, string Inputs);
public sealed record DepositPosition(decimal Earned, decimal Paid, decimal Due, decimal Unreleased,
    decimal Fresh, DateOnly? Applied, DateOnly? NextDue);

// Reviewed scheme terms in ecs_interest_coverage.inputs. CreditAnchor is a contractual
// period boundary, independent of migration, branch reopening and financial year.
public sealed record MemberDepositRule(string Basis, int Days, int Precision, int Months,
    DateOnly CreditAnchor, DateOnly QualifiesFrom, DateOnly? StopExclusive, string Closure)
{
    public static MemberDepositRule Read(EcsInterestCoverage c, int frequency)
    {
        using var doc = JsonDocument.Parse(c.Inputs);
        if (!doc.RootElement.TryGetProperty("rule", out var json) ||
            json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("Precision",out _) ||
            !json.TryGetProperty("StopExclusive",out _) || json.Deserialize<MemberDepositRule>() is not { } rule ||
            rule.Basis is not ("closing" or "opening") || rule.Days is not (360 or 365 or 366)
            || rule.Months != frequency || frequency is not (1 or 3 or 6 or 12)
            || rule.Precision is not (0 or 2) || rule.Closure != "through_previous_day"
            || rule.CreditAnchor == default || rule.QualifiesFrom == default
            || rule.CreditAnchor > c.First_Uncovered || rule.StopExclusive < rule.QualifiesFrom)
            throw new InvalidOperationException($"Review scheme rules for deposit {c.Account_Id}, member {c.Member_Id}.");
        return rule;
    }
}

public static class EcsDailyDepositInterest
{
    private static DateOnly Date(DateTime day) => DateOnly.FromDateTime(day);
    private static DateTime Midnight(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);
    private static DateOnly Month(DateOnly start, int n) =>
        Date(EcsRdReceiptAppropriator.AddMonthsKeepEnd(Midnight(start),n));
    private static decimal Round(decimal amount, int precision = 0) =>
        decimal.Round(amount,precision,MidpointRounding.AwayFromZero);

    public static string Product(string type) => type switch
    {
        "F" => "FD", "C" => "CC", "R" => "RD",
        _ => throw new InvalidOperationException("Unsupported term deposit scheme.")
    };

    // Derive releases from the original schedule, never from the latest daily ledger row.
    public static DepositPosition Position(TermDeposit_Master m, string type, DateOnly day,
        decimal calculated, decimal paid, decimal? settlement = null)
    {
        var maturity = Date(m.MaturityDate);
        var periods = new EcsDepositInterestCalculator(m,type,false,0,0,null).Due(m.MaturityDate);
        var released = periods.Where(x => Date(x.Due) <= day).ToList();
        var eligible = settlement ?? (type == "R" && day >= maturity ? calculated : released.Sum(x => x.Amount));
        var fresh = settlement.HasValue ? eligible - calculated : Math.Max(0, eligible - calculated);
        var earned = calculated + fresh;
        var applied = settlement.HasValue || type == "R" && day >= maturity
            ? (day < maturity ? day : maturity) : released.Count == 0 ? (DateOnly?)null : Date(released[^1].Due);
        return new(earned,paid,eligible-paid,Math.Max(0,earned-eligible),fresh,applied,
            settlement.HasValue || day >= maturity ? null :
            periods.FirstOrDefault(x => Date(x.Due)>day) is { } next ? Date(next.Due) : maturity);
    }

    public static decimal RdMaturity(TermDeposit_Master m, decimal received, IEnumerable<TermDeposit_Roi_Template> bands)
    {
        var refund = new DtoEcsRdRefundLine { Instalment=m.DepositAmount, Received=(double)received,
            ValueDate=m.ValueDate, MaturityDate=m.MaturityDate, MaturityAmount=m.MaturityAmount,
            TDScheme_Id=m.TDScheme_Id, PeriodInMonths=m.PeriodInMonths, RateOfInterest=m.RateOfInterest };
        EcsRdRefundCalculator.Compute(refund,m.MaturityDate,bands,[]);
        if (refund.Block != null) throw new InvalidOperationException(refund.Block);
        return (decimal)refund.Interest;
    }

    public static IEnumerable<DepositAccrual> Term(TermDeposit_Master m, string type, bool legacy,
        IEnumerable<TermDeposit_Trn> history, EcsInterestCoverage c, DateOnly end,
        IEnumerable<TermDeposit_Roi_Template> bands)
    {
        var start = Date(m.ValueDate);
        var maturity = Date(m.MaturityDate);
        var from = c.First_Uncovered;
        if (end > maturity) end = maturity;
        if (from >= end) yield break;
        var p = (decimal)m.DepositAmount;
        var rate = (decimal)m.RateOfInterest;
        var max = (decimal)m.MaturityAmount - p;
        var f = m.InterestPayableFrequency;
        var compound = m.PeriodInMonths > 0 ? m.CompoundFrequency : 0;
        bool rd = type == "R";
        bool periodic = type == "F" && m.PeriodInMonths > 0 && f is 1 or 3 or 6 or 12;
        if (from < start || p <= 0 || rate < 0 || maturity <= start || c.Anchor_Date != start ||
            (rd && m.PeriodInMonths <= 0) || (!rd && (max < 0 || compound is not (0 or 1 or 3 or 6 or 12 or 13)
                || (!periodic && m.PeriodInMonths > 0 && f is not (0 or 13)))))
            throw new InvalidOperationException($"Check deposit terms and rounding anchor for {m.TD_Id}.");
        var receipts = history.Where(t => t.DepositReceiptAmount != 0).ToList();
        var boundaries = new SortedSet<DateOnly> { end };
        if (rd)
            foreach (var t in receipts) boundaries.Add(Date(t.Trn_Date));
        int interval = rd ? 1 : periodic ? f : compound is 1 or 3 or 6 or 12 ? compound : 0;
        if (interval > 0)
            for (int i = interval; i <= m.PeriodInMonths && Month(start,i) < end; i += interval)
                boundaries.Add(Month(start,i));
        decimal posted = c.Posted_Target;
        foreach (var through in boundaries.Where(d => d > from && d <= end))
        {
            decimal exact;
            var due = maturity;
            decimal received = receipts.Where(t => Date(t.Trn_Date) < through).Sum(t => (decimal)t.DepositReceiptAmount);
            if (rd)
            {
                // Spec 36 §5.4 credits completed months only. Receipts on the exclusive
                // boundary belong to the following interval. No instalments are inferred.
                int n = Math.Min(m.PeriodInMonths, Math.Min(EcsRdReceiptAppropriator.InstalmentCount((double)received,m.DepositAmount),
                    EcsRdRefundCalculator.CompletedMonths(m.ValueDate, Midnight(through))));
                if (received < 0) throw new InvalidOperationException("Negative RD principal.");
                exact = p * n * (n+1) * rate / 2400m;
                if (through == maturity) exact = RdMaturity(m,received,bands);
            }
            else if (periodic)
            {
                int completed = EcsRdRefundCalculator.CompletedMonths(m.ValueDate,Midnight(from)) / f;
                var previous = Month(start,completed*f);
                var next = Month(start,(completed+1)*f);
                if (next < maturity && (completed+1)*f <= m.PeriodInMonths) due = next;
                decimal full = Round(p*rate*f/(m.IsDiscountRate ? 1200m+rate : 1200m));
                // Long months and discounted contracts cannot earn more than the next coupon.
                exact = through == maturity ? max : Math.Min(max, completed*full +
                    (through == due ? full : Math.Min(full,p*rate*(through.DayNumber-previous.DayNumber)/36500m)));
            }
            else
            {
                exact = through == maturity ? max : Math.Min(max,EcsDepositInterestCalculator.CumulativeExact(
                    p,rate,m.ValueDate,Midnight(through),compound,legacy));
                if (compound is 1 or 3 or 6 or 12)
                {
                    int months = EcsRdRefundCalculator.CompletedMonths(m.ValueDate,Midnight(through));
                    int step = legacy && compound == 1 ? 12 : compound;
                    var next = Month(start,(months/step+1)*step);
                    if (next < maturity) exact = Math.Min(exact,EcsDepositInterestCalculator.CumulativeExact(
                        p,rate,m.ValueDate,Midnight(next),compound,legacy));
                }
            }
            var target = through == maturity ? exact : rd ? Round(exact) : Math.Min(max,Round(exact));
            if (target < posted) throw new InvalidOperationException($"Reconcile deposit {m.TD_Id} before reducing accrued interest.");
            yield return new(from,through,start,due,exact,target,target-posted,
                JsonSerializer.Serialize(new { p,rate,received,f,compound,legacy,maturity,m.MaturityAmount,m.IsDiscountRate }));
            posted = target;
            from = through;
        }
    }

    public static IEnumerable<DepositAccrual> Member(MemberDepositRule rule, EcsInterestCoverage c,
        IEnumerable<Deposit_Trn> history, IEnumerable<Deposit_Roi_Templates> rates, DateOnly end)
    {
        var from = c.First_Uncovered;
        if (rule.StopExclusive is { } stop && end > stop) end = stop;
        if (end <= from) yield break;
        var moves = history.Where(t => t.Receipt_Amount != t.Paid_Amount)
            .GroupBy(t => Date(t.Trn_Date).AddDays(rule.Basis == "opening" ? 1 : 0))
            .ToDictionary(g => g.Key,g => g.Sum(t => (decimal)t.Receipt_Amount-(decimal)t.Paid_Amount));
        var active = rates.Where(r => r.is_Active && r.Wef != null).OrderBy(r => r.Wef).ToList();
        if (active.GroupBy(r => r.Wef).Any(g => g.Select(r => r.Interest_Rate).Distinct().Count()>1))
            throw new InvalidOperationException($"Conflicting rates for deposit {c.Account_Id}.");
        var dates = new SortedSet<DateOnly>(moves.Keys) { end,rule.QualifiesFrom };
        foreach (var rate in active) dates.Add(rate.Wef!.Value);
        var exact = c.Exact_Accumulated;
        var posted = c.Posted_Target;
        var anchor = c.Anchor_Date;
        int i = rule.Months;
        while (Month(rule.CreditAnchor,i) <= from) i += rule.Months;
        var due = Month(rule.CreditAnchor,i);
        while (from < end)
        {
            if (from == Month(rule.CreditAnchor,i-rule.Months) && anchor < from)
            {
                anchor = from;
                exact = posted = 0;
            }
            var through = dates.GetViewBetween(from.AddDays(1), end).Min;
            if (due < through) through = due;
            var balance = moves.Where(x => x.Key <= from).Sum(x => x.Value);
            var rate = active.LastOrDefault(r => r.Wef <= from);
            if (balance < 0 || balance > 0 && from >= rule.QualifiesFrom && (rate == null || rate.Interest_Rate < 0))
                throw new InvalidOperationException($"Check balance and effective rate for deposit {c.Account_Id} at {from}.");
            decimal pct = from >= rule.QualifiesFrom && rate != null ? (decimal)rate.Interest_Rate : 0;
            exact += balance*pct*(through.DayNumber-from.DayNumber)/(100m*rule.Days);
            var target = Round(exact,rule.Precision);
            if (target < posted) throw new InvalidOperationException($"Reconcile deposit {c.Account_Id} earnings.");
            yield return new(from,through,anchor,due,exact,target,target-posted,
                JsonSerializer.Serialize(new { rule,balance,pct,wef=rate?.Wef }));
            posted = target;
            from = through;
            if (from == due)
            {
                i += rule.Months;
                due = Month(rule.CreditAnchor,i);
            }
        }
    }

    public static DepositPosition MemberPosition(EcsInterestCoverage c, IEnumerable<EcsInterestEvent> events,
        DateOnly day, decimal paymentsSinceOpening, IEnumerable<DepositAccrual> pending, bool closure)
    {
        var projected = pending.ToList();
        var earnings = events.Where(e => e.Kind != "opening" && e.BusinessDate <= day)
            .Select(e => (e.Due_Date,e.Amount)).Concat(projected.Select(a => (Due_Date:(DateOnly?)a.Due,a.Amount))).ToList();
        var total = c.Opening_Unpaid + earnings.Sum(x => x.Amount);
        var released = closure ? total : c.Opening_Due +
            events.Where(e => e.Kind == "opening" && e.Due_Date > c.Opening_Date && e.Due_Date <= day).Sum(e => e.Amount)
            + earnings.Where(x => x.Due_Date <= day).Sum(x => x.Amount);
        if (released > total || paymentsSinceOpening > released)
            throw new InvalidOperationException($"Reconcile deposit {c.Account_Id} payments and scheduled releases.");
        return new(total,paymentsSinceOpening,released-paymentsSinceOpening,total-released,
            projected.Sum(a => a.Amount),null,earnings.Where(x => x.Due_Date > day).Min(x => x.Due_Date));
    }
}
