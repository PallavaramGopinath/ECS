using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed record DailyLoanTotals(decimal Ordinary, decimal Penal, int Checkpoints);
public sealed record LoanInterestPosition(LoanInterestBalance Ordinary, LoanInterestBalance Penal);

/// <summary>Runs after calendar validation, inside the existing branch lock and Day End transaction.</summary>
public sealed class EcsDailyLoanInterestHandler(IUnitOfWork work)
{
    private const string Rule = "loan-41a-v1";
    private EcsDailyLoanInterestRepository Repository => work.DailyLoanInterest;

    /// <summary>Booked earnings only. Null identifies a legacy branch or pre-cutover date.</summary>
    public async Task<LoanInterestPosition?> PositionAsync(string branch, decimal loanId, DateOnly asOf)
    {
        var cutover = await Repository.CutoverAsync(branch);
        if (cutover == null || asOf < cutover.Cutover_Date) return null;
        var history = await Repository.HistoryAsync(branch, [loanId], asOf);
        var exemption=history.Coverage.Any(c=>c.Head==Ordinary) ? null :
            (await Repository.ReadAsync(branch,asOf,onlyLoans:[loanId])).Accounts.SingleOrDefault();
        LoanInterestBalance Head(string head)
        {
            var c = history.Coverage.SingleOrDefault(x => x.Head == head);
            if (c == null && (head == Penal || exemption?.OrdinaryExempt==true)) return default;
            if (c?.Reconciled_By == null || c.Direction != "receivable")
                throw new InvalidOperationException($"{branch} loan {loanId}: unreconciled {head} coverage.");
            return Balance(Periods(history.Events[c.Stream_Id], history.Allocations[c.Stream_Id], asOf), asOf);
        }
        return new(Head(Ordinary), Head(Penal));
    }

    public static LoanInterestTerms Terms(DailyLoanAccount account, EcsInterestCoverage? ordinary = null)
    {
        var loan = account.Loan;
        var scheme = account.Scheme ?? throw new InvalidOperationException("Missing verified loan scheme.");
        if (account.Expired == true && account.ExpiredOn == null)
            throw new InvalidOperationException("Missing member expiry date.");
        if (account.Expired == null && scheme.Is_Member)
            throw new InvalidOperationException("Missing member for loan.");
        // Legacy Grace_Prd does not specify units. Use the reviewed days and optional
        // earlier stop from opening coverage, retaining them in each subsequent checkpoint.
        int? graceDays = null;
        DateOnly? contractualStop = null;
        if (ordinary != null)
        {
            using var doc = JsonDocument.Parse(ordinary.Inputs);
            if (doc.RootElement.TryGetProperty("graceDays", out var grace)) graceDays = grace.GetInt32();
            if (doc.RootElement.TryGetProperty("stopExclusive", out var limit) && limit.ValueKind != JsonValueKind.Null)
                contractualStop = limit.Deserialize<DateOnly>();
        }
        if (graceDays < 0 || (loan.Grace_Prd != 0 && graceDays == null))
            throw new InvalidOperationException("Reconcile the contractual grace period in days before cutover.");
        if (scheme.IsCompound_Int)
            throw new InvalidOperationException("Compound loan requires a separate contractual interest rule.");
        DateOnly? stop = account.Expired == true ? DateOnly.FromDateTime(account.ExpiredOn!.Value).AddDays(1) : null;
        if (contractualStop.HasValue && (!stop.HasValue || contractualStop < stop)) stop = contractualStop;
        if (loan.Loan_Type == (int)LoanCategory.LoansOnRecurringDeposits)
        {
            // Spec 18: outstanding principal, no penal, maturity itself is excluded.
            var maturity = DateOnly.FromDateTime(loan.Last_DueDate ??
                throw new InvalidOperationException("Missing pledged RD maturity."));
            return new(maturity, 1, graceDays ?? 0, 2, 0, (decimal)loan.Roi, 0, stop < maturity ? stop : maturity);
        }
        var first = DateOnly.FromDateTime(loan.FirstInt_DueDate ??
            throw new InvalidOperationException("Missing first interest due date."));
        int months = scheme.Int_Frequency switch
        {
            1 => 1, 4 => 3, 6 => 6, 12 => 12,
            _ => throw new InvalidOperationException($"Unknown interest frequency {scheme.Int_Frequency}.")
        };
        return new(first, months, graceDays ?? 0, scheme.Int_Application, account.PenalExempt ? 0 : scheme.PI_Application,
            (decimal)loan.Roi, (decimal)loan.Pi, stop);
    }

    public async Task<DailyLoanTotals> CloseAsync(DtoDayProcess process)
    {
        string branch = process.BrCode!;
        var day = DateOnly.FromDateTime(process.ProcessDate);
        var cutover = await Repository.CutoverAsync(branch);
        if (cutover == null || day < cutover.Cutover_Date) return new(0, 0, 0);
        var end = ExclusiveEnd(day, await work.EcsDemand.IsLastBusinessDayOfMonthAsync(process.ProcessDate, branch));
        // Rates can change over a holiday. Do not import future-dated transactions.
        var book = await Repository.ReadAsync(branch, day, end.AddDays(-1));
        var accounts = book.Accounts.Where(a => book.Rows[a.Loan.Loan_Id].Any(t => t.Disb_Amt > 0)
            || book.Coverage.Contains(a.Loan.Loan_Id)).ToList();
        var newStreams = new List<EcsInterestCoverage>();
        foreach (var account in accounts)
        {
            var loan = account.Loan;
            if(account.NoInterest) continue;
            var streams = book.Coverage[loan.Loan_Id];
            var terms = ForAccount(account, () => Terms(account, streams.SingleOrDefault(c => c.Head == Ordinary)));
            foreach (var head in RequiredHeads(terms,account))
            {
                var c = streams.SingleOrDefault(x => x.Head == head);
                if (c != null)
                {
                    if (c.Member_Id != loan.Mem_Id || c.Direction != "receivable" || c.Reconciled_By == null)
                        throw new InvalidOperationException($"{branch} loan {loan.Loan_Id}: invalid {head} coverage.");
                    continue;
                }
                if(head==Penal && account.CollectionRule!=null)
                    throw new InvalidOperationException($"Loan {loan.Loan_Id} needs reviewed historical penalties.");
                // Opening data must be independently reconciled. Only fresh issues can start at zero.
                var first = book.Rows[loan.Loan_Id].FirstOrDefault(t => t.Disb_Amt > 0)
                    ?? throw new InvalidOperationException($"{branch} loan {loan.Loan_Id}: missing issue and {head} coverage.");
                var issued = DateOnly.FromDateTime(first.Disb_Date ?? first.Trn_Date);
                if (issued < cutover.Cutover_Date || issued != day || first.Trn_Status != "I"
                    || loan.Loan_Oe || first.TrnTr_Oe)
                    throw new InvalidOperationException($"{branch} loan {loan.Loan_Id}: missing {head} opening coverage.");
                newStreams.Add(new()
                {
                    BrCode = branch, Account_Id = loan.Loan_Id, Member_Id = loan.Mem_Id, Product = "LOAN",
                    Head = head, Direction = "receivable", Opening_Date = issued, Anchor_Date = issued,
                    First_Uncovered = issued, Rule_Version = Rule, Reconciled_By = process.Created_By,
                    Reconciled_At = DateTime.Now, Inputs = JsonSerializer.Serialize(new { issue = first.Trn_Id })
                });
            }
        }
        if (newStreams.Count != 0)
        {
            Repository.Stage(newStreams);
            await work.CompleteAsync();
        }

        var byLoan = newStreams.ToLookup(c => c.Account_Id);
        var events = new List<EcsInterestEvent>();
        var receipts = new List<(EcsInterestEvent Event, EcsInterestAllocation Allocation)>();
        var ledgers = new List<Loan_Trn>();
        var (last, serials) = await Repository.SerialsAsync(branch);
        foreach (var account in accounts)
        {
            decimal id = account.Loan.Loan_Id;
            var streams = book.Coverage[id].Concat(byLoan[id]).ToDictionary(c => c.Head);
            var plan = ForAccount(account, () => Plan(account, book, streams, day, end, process, cutover.Cutover_Date));
            foreach (var e in plan.Events)
            {
                if (e.Kind == "earning" && e.Source == "day_end")
                {
                    decimal key = BranchScopedId.Next(branch, last);
                    last = key;
                    int serial = serials[id] = checked(serials.GetValueOrDefault(id) + 1);
                    ledgers.Add(CreateLedgerRow(e, id, key, serial));
                }
                events.Add(e);
            }
            receipts.AddRange(plan.Settlements);
        }
        if (ledgers.Count != 0)
        {
            Repository.Stage(ledgers);
            await work.CompleteAsync();
        }
        // The database guard verifies each ledger link and advances coverage. Flush at most
        // one event per stream per batch so EF ordering cannot invert adjoining intervals.
        foreach (var batch in events.GroupBy(e => e.Stream_Id)
                     .SelectMany(g => g.Select((e, i) => (e, i))).GroupBy(x => x.i).OrderBy(g => g.Key))
        {
            Repository.Stage(batch.Select(x => x.e));
            await work.CompleteAsync();
        }
        if (receipts.Count > 0)
        {
            foreach (var (e, allocation) in receipts) allocation.Event_Id = e.Event_Id;
            Repository.Stage(receipts.Select(x => x.Allocation));
            await work.CompleteAsync();
        }
        await Repository.VerifyAsync(branch, events);
        var daily = events.Where(e => e.Source == "day_end").ToList();
        return new(daily.Where(e => e.Head == Ordinary).Sum(e => e.Amount),
            daily.Where(e => e.Head == Penal).Sum(e => e.Amount), daily.Count(e => e.Kind == "checkpoint"));
    }

    public static Loan_Trn CreateLedgerRow(EcsInterestEvent earning, decimal loanId, decimal trnId, int serial)
    {
        if (earning.Kind != "earning" || earning.Source != "day_end" || earning.Amount <= 0 ||
            earning.Head is not (Ordinary or Penal) || earning.Ledger_Id.HasValue)
            throw new InvalidOperationException("Only a new positive daily earning can create a loan entry.");
        var zero = BranchScopedId.Floor(earning.BrCode);
        var cutoff = earning.Period_End.ToDateTime(TimeOnly.MinValue);
        earning.Ledger_Id = trnId;
        return new Loan_Trn
        {
            BrCode = earning.BrCode, Loan_Id = loanId, Trn_Id = trnId, Trn_Status = "A", Trn_SlNo = serial,
            Trn_Date = earning.BusinessDate.ToDateTime(TimeOnly.MinValue),
            Due_Date = earning.Due_Date?.ToDateTime(TimeOnly.MinValue),
            IntCalc_Amt = earning.Head == Ordinary ? (double)earning.Amount : 0,
            IntCalc_Date = earning.Head == Ordinary ? cutoff : null,
            PICalc_Amt = earning.Head == Penal ? (double)earning.Amount : 0,
            PICalc_Date = earning.Head == Penal ? cutoff : null,
            Demand_Id = zero, Voc_Id = zero, Voc_Status = "V", Yr_Id = earning.Yr_Id, Usr_Id = earning.Usr_Id
        };
    }

    private static T ForAccount<T>(DailyLoanAccount account, Func<T> action)
    {
        try { return action(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"{account.Loan.BrCode} loan {account.Loan.Loan_Id}: {ex.Message}", ex);
        }
    }

    private static IEnumerable<string> RequiredHeads(LoanInterestTerms terms,DailyLoanAccount account)
    {
        if(!account.OrdinaryExempt) yield return Ordinary;
        if (account.CollectionRule!=null || EcsInterestCalculator.PenalApplies(terms.PenalApplication)) yield return Penal;
    }

    public sealed class LoanPlan
    {
        public List<EcsInterestEvent> Events { get; } = [];
        public List<(EcsInterestEvent Event, EcsInterestAllocation Allocation)> Settlements { get; } = [];
    }

    public static LoanPlan Plan(DailyLoanAccount account, DailyLoanBook book,
        IReadOnlyDictionary<string, EcsInterestCoverage> streams, DateOnly day, DateOnly end,
        DtoDayProcess process, DateOnly cutover, DateOnly? projectionStart=null)
    {
        if(account.CollectionRule==null && streams.TryGetValue(Penal,out var retained) &&
            EcsOpeningPreparation.IsCollection(retained))
            throw new InvalidOperationException("Missing or expired collection-only rule.");
        if(account.NoInterest) return new LoanPlan();
        var terms = Terms(account, streams.GetValueOrDefault(Ordinary));
        var loan = account.Loan;
        if (loan.BrCode != process.BrCode || streams.Values.Any(c => c.BrCode != loan.BrCode
            || c.Account_Id != loan.Loan_Id || c.Member_Id != loan.Mem_Id))
            throw new InvalidOperationException("Loan coverage belongs to another account or branch.");
        var rows = book.Rows[loan.Loan_Id].ToList();
        var rates = book.Rates[loan.Loan_Id].ToList();
        if (rates.GroupBy(r => r.Roi_Wef.Date).Any(g => g.Select(r => (r.Roi, r.Pi)).Distinct().Count() > 1))
            throw new InvalidOperationException("Conflicting society rates on the same date.");
        var plan = new LoanPlan();
        var ordinary = streams.GetValueOrDefault(Ordinary);
        if (ordinary==null && !account.OrdinaryExempt) throw new InvalidOperationException("Missing ordinary coverage.");
        decimal Overdue(DateOnly on)
        {
            if(ordinary==null) return 0;
            var periods = Periods(book.Events[ordinary.Stream_Id],book.Allocations[ordinary.Stream_Id], on);
            foreach (var e in plan.Events.Where(x => x.Head == Ordinary && x.Kind == "earning" && x.Period_End <= on))
                periods.Add(new(e.Due_Date!.Value, e.Overdue_Date!.Value, e.Amount, 0));
            var collected = plan.Settlements.Where(s => s.Event.Head == Ordinary && s.Event.Overdue_Date <= on
                && s.Allocation.Effective_Date <= on).Sum(s => s.Allocation.Amount);
            return Balance(periods, on).Overdue - collected;
        }

        foreach (var head in RequiredHeads(terms,account))
        {
            if(!streams.TryGetValue(head,out var c))
                throw new InvalidOperationException($"Missing {head} coverage.");
            bool collection=head==Penal && account.CollectionRule!=null;
            var past = book.Events[c.Stream_Id].ToList();
            var priorAllocations = book.Allocations[c.Stream_Id].ToList();
            var linked = past.Where(e => e.Ledger_Id.HasValue).Select(e => e.Ledger_Id!.Value).ToHashSet();
            var recent = rows.Where(t => DateOnly.FromDateTime(t.Trn_Date) >= cutover).ToList();
            double Earned(Loan_Trn t) => head == Ordinary ? t.IntCalc_Amt : t.PICalc_Amt;
            double Paid(Loan_Trn t) => head == Ordinary ? t.IntColl_Amt : t.PIColl_Amt;
            var unlinked = recent.Where(t => Earned(t) != 0 && !linked.Contains(t.Trn_Id)).ToList();
            if(collection)
            {
                EcsOpeningPreparation.ValidateCollection(account,c,past,rows,cutover,day);
                if(recent.Any(t=>t.PICalc_Amt!=0 || t.PIColl_Amt<0 ||
                    t.PIColl_Amt!=0 && t.PIColl_Amt!=Math.Round(t.PIColl_Amt,2)))
                    throw new InvalidOperationException("Unexpected collection-only movement.");
            }
            IReadOnlyList<LoanInterestStep> steps = collection ? [] : Calculate(terms, head, c.First_Uncovered, end, PriorProduct(c), c.Posted_Target,
                rows, rates, Overdue, projectionStart);
            // An existing verified receipt may already have booked the holiday gap.
            // Reuse its ledger row only when the amount and exclusive cutoff agree.
            foreach (var step in steps)
            {
                var receipt = unlinked.SingleOrDefault(t => t.Trn_Status == "R"
                    && (head == Ordinary ? t.IntCalc_Date : t.PICalc_Date)?.Date == step.End.ToDateTime(TimeOnly.MinValue));
                if (receipt != null)
                {
                    if ((decimal)Earned(receipt) != step.Amount || DateOnly.FromDateTime(receipt.Trn_Date) != day)
                        throw new InvalidOperationException($"Reconcile {head} receipt {receipt.Trn_Id} before closing.");
                    unlinked.Remove(receipt);
                }
                plan.Events.Add(new()
                {
                    BrCode = c.BrCode, Stream_Id = c.Stream_Id, Head = head, BusinessDate = day,
                    Kind = step.Amount == 0 ? "checkpoint" : "earning", Amount = step.Amount,
                    Ledger_Type = step.Amount == 0 ? null : "loan_trn", Ledger_Id = receipt?.Trn_Id,
                    Period_Start = step.Start, Period_End = step.End, Anchor_Date = c.Anchor_Date,
                    Due_Date = step.Due, Overdue_Date = step.Overdue, Rule_Version = Rule,
                    Source = receipt == null ? "day_end" : "receipt",
                    Source_Ref = $"{step.Start:yyyyMMdd}/{step.End:yyyyMMdd}",
                    Posted_Target = step.Target, Exact_Target = step.Exact,
                    Inputs = JsonSerializer.Serialize(new { product36500 = step.Product, step.PrincipalBase,
                        step.Rate, graceDays = terms.GraceDays, stopExclusive = terms.StopExclusive,
                        terms.InterestApplication, terms.PenalApplication }),
                    Yr_Id = process.YrId, Usr_Id = process.Created_By
                });
            }
            if (unlinked.Count != 0)
                throw new InvalidOperationException($"Unreconciled {head} calculation on row {unlinked[0].Trn_Id}.");

            var open = past.Where(e => e.Kind is "opening" or "earning").ToList();
            var periods = Periods(past, priorAllocations, day);
            var amounts = open.Zip(periods).ToDictionary(x => x.First, x => x.Second.Unpaid);
            foreach (var e in plan.Events.Where(e => e.Head == head && e.Kind == "earning"))
                amounts.Add(e, e.Amount);
            var reversed = priorAllocations.Where(a => a.Reverses.HasValue).Select(a => a.Reverses!.Value).ToHashSet();
            foreach (var r in recent.Where(t => Paid(t) != 0))
            {
                var remaining = (decimal)Paid(r) - priorAllocations.Where(a => a.Kind == "settlement"
                    && a.Destination_Type == "loan_trn" && a.Destination_Id == r.Trn_Id
                    && !reversed.Contains(a.Allocation_Id)).Sum(a => a.Amount);
                if (remaining == 0) continue;
                if (remaining < 0 || DateOnly.FromDateTime(r.Trn_Date) != day)
                    throw new InvalidOperationException($"Reconcile backdated {head} settlement {r.Trn_Id}.");
                foreach (var e in amounts.Keys.Where(e => e.Period_End <= day && (!collection || e.Due_Date<=day) && amounts[e] > 0)
                             .OrderBy(e => e.Due_Date).ThenBy(e => e.Period_Start).ToList())
                {
                    var applied = Math.Min(remaining, amounts[e]);
                    plan.Settlements.Add((e, new()
                    {
                        BrCode = c.BrCode, Stream_Id = c.Stream_Id, Event_Id = e.Event_Id, Kind = "settlement",
                        Period_Start = e.Period_Start, Period_End = e.Period_End,
                        Effective_Date = day, Due_Date = e.Due_Date!.Value, Destination_Type = "loan_trn",
                        Destination_Id = r.Trn_Id, Amount = applied, Usr_Id = process.Created_By
                    }));
                    amounts[e] -= applied;
                    remaining -= applied;
                    if (remaining == 0) break;
                }
                if (remaining != 0) throw new InvalidOperationException($"Unmatched {head} collection {r.Trn_Id}.");
            }
            decimal unpaid = rows.Sum(t => (decimal)Earned(t) - (decimal)Paid(t))
                + plan.Events.Where(e => e.Head == head && e.Source == "day_end").Sum(e => e.Amount);
            if (unpaid != amounts.Values.Sum())
                throw new InvalidOperationException($"Ledger and {head} allocations disagree.");
        }
        return plan;
    }
}
