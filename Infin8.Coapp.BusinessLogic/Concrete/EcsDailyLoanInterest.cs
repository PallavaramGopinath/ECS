using System.Text.Json;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.BusinessLogic;

/// <summary>Overdue is the overdue portion of Due. Unreleased + Due is the unpaid amount.</summary>
public readonly record struct LoanInterestBalance(decimal Unreleased, decimal Due, decimal Overdue)
{
    public decimal Unpaid => Unreleased + Due;
}

public sealed record LoanInterestPeriod(DateOnly Due, DateOnly Overdue, decimal Earned, decimal Settled)
{
    public decimal Unpaid => Earned - Settled;
}

public sealed record LoanInterestTerms(DateOnly FirstDue, int FrequencyMonths, int GraceDays,
    int InterestApplication, int PenalApplication, decimal Roi, decimal Pi, DateOnly? StopExclusive = null)
{
    // Always advance from the original day so a short February does not move a 31st to the 28th.
    public DateOnly DueAfter(DateOnly day)
    {
        if (day < FirstDue) return FirstDue;
        int months = (day.Year - FirstDue.Year) * 12 + day.Month - FirstDue.Month;
        int offset = months / FrequencyMonths * FrequencyMonths;
        var due = FirstDue.AddMonths(offset);
        return due > day ? due : FirstDue.AddMonths(offset + FrequencyMonths);
    }

    public DateOnly OverdueFrom(DateOnly due) => due.AddDays(GraceDays + 1);
}

public sealed record LoanInterestStep(DateOnly Start, DateOnly End, DateOnly Due, DateOnly Overdue,
    decimal PrincipalBase, decimal Rate, decimal Product, decimal Target, decimal Amount)
{
    public decimal Exact => Product / 36500m;
}

/// <summary>Spec 41a §§2–4. All dates are business-calendar dates and all ends are exclusive.</summary>
public static class EcsDailyLoanInterest
{
    public const string Ordinary = "ordinary";
    public const string Penal = "penal";

    public static DateOnly ExclusiveEnd(DateOnly businessDay, bool lastWorkingDay) =>
        lastWorkingDay ? new DateOnly(businessDay.Year, businessDay.Month, 1).AddMonths(1) : businessDay.AddDays(1);

    // Release is derived from the contractual date. Release and salary demand references
    // do not earn or settle money. Reversals restore the original period.
    public static List<LoanInterestPeriod> Periods(IEnumerable<EcsInterestEvent> history,
        IEnumerable<EcsInterestAllocation> allocations, DateOnly asOf)
    {
        var events = history.Where(e => e.BusinessDate <= asOf).ToList();
        var applicable = allocations.Where(a => a.Effective_Date <= asOf).ToList();
        var reversed = applicable.Where(a => a.Reverses.HasValue).Select(a => a.Reverses!.Value).ToHashSet();
        var paid = applicable.Where(a => a.Kind == "settlement" && !reversed.Contains(a.Allocation_Id))
            .ToLookup(a => a.Event_Id);
        var adjustments = events.Where(e => e.Kind == "correction").ToLookup(e => e.Corrects);
        List<LoanInterestPeriod> result = [];
        foreach (var e in events.Where(e => e.Kind is "earning" or "opening"))
        {
            if (e.Due_Date is not { } due || e.Overdue_Date is not { } overdue || overdue < due)
                throw new InvalidOperationException($"Missing or invalid loan due dates for event {e.Event_Id}.");
            decimal earned = e.Amount + adjustments[e.Event_Id].Sum(a => a.Amount);
            decimal settled = paid[e.Event_Id].Sum(a => a.Amount);
            if (settled > earned) throw new InvalidOperationException($"Over-settled event {e.Event_Id}.");
            result.Add(new(due, overdue, earned, settled));
        }
        return result;
    }

    public static LoanInterestBalance Balance(IEnumerable<LoanInterestPeriod> periods, DateOnly day)
    {
        decimal unreleased = 0, due = 0, overdue = 0;
        foreach (var item in periods)
        {
            if (item.Due > day) unreleased += item.Unpaid;
            else
            {
                due += item.Unpaid;
                if (item.Overdue <= day) overdue += item.Unpaid;
            }
        }
        return new(unreleased, due, overdue);
    }

    // Persist the unrounded numerator as well as the decimal quotient. Repeatedly
    // adding rounded quotients would lose a half-rupee midpoint on long runs.
    public static decimal PriorProduct(EcsInterestCoverage coverage)
    {
        using var inputs = JsonDocument.Parse(coverage.Inputs);
        if (inputs.RootElement.TryGetProperty("product36500", out var saved))
        {
            decimal product = saved.GetDecimal();
            if (product / 36500m != coverage.Exact_Accumulated)
                throw new InvalidOperationException("Loan interest coverage does not match the stored product.");
            return product;
        }
        return coverage.Exact_Accumulated * 36500m;
    }

    public static IReadOnlyList<LoanInterestStep> Calculate(LoanInterestTerms terms, string head,
        DateOnly start, DateOnly end, decimal product, decimal posted, IReadOnlyList<Loan_Trn> rows,
        IReadOnlyList<Loan_Roi> rates, Func<DateOnly, decimal> overdueInterest, DateOnly? projectionStart=null)
    {
        if (head is not (Ordinary or Penal) || terms.InterestApplication is not (1 or 2)
            || terms.PenalApplication is < 0 or > 3 || terms.GraceDays < 0 || terms.FrequencyMonths <= 0)
            throw new InvalidOperationException("Invalid loan interest application or schedule.");
        if (head == Penal && !EcsInterestCalculator.PenalApplies(terms.PenalApplication)) return [];
        if (terms.StopExclusive is { } stop && stop < end) end = stop;
        if (start >= end) return [];

        var steps = new List<LoanInterestStep>();
        var cuts = new SortedSet<DateOnly> { start, end };
        void Split(DateOnly date) { if (date > start && date < end) cuts.Add(date); }
        if (projectionStart is DateOnly boundary) Split(boundary);
        foreach (var row in rows)
        {
            var date = DateOnly.FromDateTime(row.Trn_Date);
            Split(date);
            if (row.Prl_Dem != 0)
                Split(terms.OverdueFrom(DateOnly.FromDateTime(row.Due_Date ?? row.Trn_Date)));
        }
        foreach (var rate in rates) Split(DateOnly.FromDateTime(rate.Roi_Wef));
        for (var due = terms.DueAfter(start); due < end; due = terms.DueAfter(due)) Split(due);
        for (var april = new DateOnly(start.Year, 4, 1); april < end; april = april.AddYears(1)) Split(april);
        // A grace period can expire without any corresponding ledger movement.
        if (head == Penal && terms.PenalApplication == 3)
            for (var d = start.AddDays(1); d < end; d = d.AddDays(1)) Split(d);

        var orderedRates = rates.OrderBy(r => r.Roi_Wef).ToArray();
        var points = cuts.ToArray();
        for (int i = 0; i < points.Length - 1; i++)
        {
            var day = points[i];
            var until = points[i + 1];
            decimal issued = 0, demanded = 0, collected = 0, aged = 0;
            foreach (var r in rows)
            {
                if (DateOnly.FromDateTime(r.Trn_Date) > day) continue;
                issued += (decimal)r.Disb_Amt;
                collected += (decimal)r.PrlColl_Amt;
                demanded += (decimal)r.Prl_Dem;
                if (r.Prl_Dem != 0 && terms.OverdueFrom(DateOnly.FromDateTime(r.Due_Date ?? r.Trn_Date)) <= day)
                    aged += (decimal)r.Prl_Dem;
            }
            var current = orderedRates.LastOrDefault(r => DateOnly.FromDateTime(r.Roi_Wef) <= day);
            var rate = head == Ordinary
                ? current == null ? terms.Roi : (decimal)current.Roi
                : current == null ? terms.Pi : (decimal)current.Pi;
            if (rate < 0) throw new InvalidOperationException($"Negative rate on {day}.");
            var basis = head == Ordinary
                ? Math.Max(0, issued - (terms.InterestApplication == 1 ? Math.Max(demanded, collected) : collected))
                : Math.Max(0, aged - collected) + (terms.PenalApplication == 3 ? overdueInterest(day) : 0);
            product += basis * rate * (until.DayNumber - day.DayNumber);
            decimal target = decimal.Round(product / 36500m, 0, MidpointRounding.AwayFromZero);
            if (target < posted) throw new InvalidOperationException($"Interest correction required on {day}.");
            var due = terms.DueAfter(day);
            steps.Add(new(day, until, due, terms.OverdueFrom(due), basis, rate, product, target, target - posted));
            posted = target;
        }
        return steps;
    }
}
