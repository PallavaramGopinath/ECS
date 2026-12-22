using System.Security.Cryptography;
using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class MemberDepositPaymentHandler(IUnitOfWork work, IEcsRdRefundHandler rdRefund, ITransactionsHandler transactions)
{
    private IMemberDepositPaymentRepository Repository => work.MemberDepositPayment;

    public async Task<MemberDepositPaymentVM> PreviewAsync(decimal memberId, string branch)
    {
        await RequireEcsAsync(branch);
        var member = await RequireMemberAsync(memberId, branch);
        var day = await Repository.GetBusinessDayAsync(branch);
        var awaitingDayBegin = day == null;
        var invalidYear = day is { Yr_Id: <= 0 };
        if (day is not { Yr_Id: > 0 })
            day = await GetPreviewDayAsync(branch);
        var map = await work.MapGeneral.GetMapGeneralAsync(branch);
        var settlement = await CalculateAsync(member, day, map, 0);
        settlement.AwaitingDayBegin = awaitingDayBegin;
        if (invalidYear)
            settlement.Blockers.Insert(0, "Check the financial year on the open business day before cancellation.");
        return settlement;
    }

    private async Task RequireEcsAsync(string branch)
    {
        var society = await work.General.GetSocietyData(branch);
        if ((society?.Bank_Type ?? 0).ToInstitutionType() != InstitutionType.ECS)
            throw new EcsRecoveryException("Member Deposit Payment is available only to ECS societies.");
    }

    private async Task<mem_master> RequireMemberAsync(decimal memberId, string branch, bool update = false)
    {
        var member = await Repository.GetMemberAsync(memberId, branch, update);
        if (member is not { membertype: 1 })
            throw new EcsRecoveryException("The member was not found in this ECS branch.");
        if (member.isaccountclosed || member.memberstatus is not (1 or 2))
            throw new EcsRecoveryException("This membership is closed or ineligible for cancellation.");
        return member;
    }

    private async Task<Business_Day> GetDayAsync(string branch, bool allowDraft = false)
    {
        var day = await Repository.GetBusinessDayAsync(branch);
        if (day == null && allowDraft)
            return await GetPreviewDayAsync(branch);
        if (day is not { Yr_Id: > 0 })
            throw new EcsRecoveryException("Run Day Begin with a valid financial year before posting this cancellation.");
        return day;
    }

    private async Task<Business_Day> GetPreviewDayAsync(string branch)
    {
        // Member Transactions can show the next working day before Day Begin.
        DayBeginInfo calendar;
        try
        {
            calendar = await work.FinYearMaster.GetDayBeginInfo(branch);
        }
        catch (InvalidOperationException)
        {
            throw new EcsRecoveryException("Check the branch calendar and financial year before previewing settlement.");
        }
        if (calendar.YearId <= 0)
            throw new EcsRecoveryException("Check the financial year for the branch business day.");
        return new Business_Day { Calendar_Date = calendar.CurrentDate, Yr_Id = calendar.YearId };
    }

    private async Task<MemberDepositPaymentVM> CalculateAsync(mem_master member, Business_Day day,
        Map_General map, decimal stagingId)
    {
        var branch = member.brcode!;
        var result = new MemberDepositPaymentVM
        {
            MemberId = member.mem_id, Member = $"{member.memberno} {member.membername}".Trim(),
            Date = day.Calendar_Date.Date, YearId = day.Yr_Id
        };

        var data = await Repository.LoadAsync(member.mem_id, branch, result.Date);
        if (await Repository.HasPendingAsync(member.mem_id, branch, stagingId))
            result.Blockers.Add("Resolve the member's other pending transactions, including any pending cancellation.");
        result.Blockers.AddRange(data.Guarantees.Select(number => $"Loan {number}: resolve the member's outstanding guarantee first."));

        AddMemberBalances(result, data, map);
        await AddDepositsAsync(result, data, map, branch);
        AddSavings(result, data, await Repository.GetSavingsAccountsAsync(member.mem_id, branch));
        await AddLoansAsync(result, branch, data.SecuredLoans);
        await AddTermDepositsAsync(result, branch, stagingId, map.FD_Excess_IntPaid_Id);

        // Legacy inactive members can still have balances. Never repeat a posted cancellation,
        // including after Day End or when a later dividend becomes payable.
        if (await Repository.HasApprovedAsync(member.mem_id, branch))
            result.Blockers.Add("Cancellation has already been approved. Use Member Dividend Payment for any later dividend.");
        else if (member.memberstatus == 2 && result.Payable == 0 && result.Recoverable == 0)
            result.Blockers.Add("This inactive member has no remaining balances to settle.");

        foreach (var line in result.Lines.Where(line => !data.Ledgers.Contains(line.LedgerId)))
            result.Blockers.Add($"{line.Particulars}: the posting ledger is missing or inactive.");
        result.CashAvailable = map.Cash_Led_Id > 0 && data.Ledgers.Contains(map.Cash_Led_Id);
        result.Banks = data.Banks;

        result.Revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            result.MemberId, member.memberstatus, result.Date, result.YearId, result.Lines, result.TermDepositIds, map.Cash_Led_Id, result.Banks
        })));
        return result;
    }

    private static void AddMemberBalances(MemberDepositPaymentVM result, MemberSettlementData data, Map_General map)
    {
        var shareRows = data.LedgerRows.Where(t => t.Trn_Type == 3 && (t.Rpt_Amt != 0 || t.Pmt_Amt != 0));
        foreach (var group in shareRows.GroupBy(t => t.Led_Id).OrderBy(g => g.Key))
        {
            var balance = Money(group.Sum(t => t.Rpt_Amt - t.Pmt_Amt));
            if (balance == 0) continue;
            if (group.Key != map.ShareCapital_Led_Id || balance < 0)
                result.Blockers.Add($"Review the share capital balance on ledger {group.Key}.");
            else
                result.Lines.Add(new(MemberSettlementKind.ShareCapital, 0, group.Key, "Share capital", false, balance));
        }

        var suspense = data.LedgerRows.Where(t => t.Trn_Type is 1 or 2)
            .GroupBy(t => (t.Trn_Type, t.Led_Id)).OrderBy(g => g.Key.Trn_Type).ThenBy(g => g.Key.Led_Id);
        foreach (var group in suspense)
        {
            bool recover = group.Key.Trn_Type == 1;
            var balance = Money(group.Sum(t => t.Rpt_Amt - t.Pmt_Amt) * (recover ? -1 : 1));
            if (balance == 0) continue;
            var ledger = data.Suspense.Find(l => l.Led_Id == group.Key.Led_Id && l.Sus_Type == group.Key.Trn_Type);
            if (ledger == null || balance < 0)
            {
                result.Blockers.Add($"Review the member suspense balance on ledger {group.Key.Led_Id}.");
                continue;
            }
            result.Lines.Add(new(recover ? MemberSettlementKind.Debtor : MemberSettlementKind.Creditor,
                0, ledger.Led_Id, ledger.Led_Name ?? "Member suspense", recover, balance));
            if (ledger.IntCalc_Application != 0)
                result.Blockers.Add($"{ledger.Led_Name}: resolve any applicable suspense interest through the suspense account first.");
        }

        foreach (var period in data.DividendPeriods)
        {
            var amount = Money(data.LedgerRows.Where(t => t.Trn_Type == 3 && t.PbleMaster_Id == period.PbleMaster_Id)
                .Sum(t => t.IntCalc_Amt - t.IntPaid_Amt));
            if (amount > 0)
                result.Lines.Add(new(MemberSettlementKind.Dividend, 0, map.Dividend_Led_Id,
                    $"Dividend {period.FromDate:dd MMM yyyy} to {period.ToDate:dd MMM yyyy}", false, amount,
                    PeriodId: period.PbleMaster_Id, SubledgerId: period.Led_Id > 0 ? period.Led_Id : map.ShareCapital_Led_Id));
        }
    }

    private async Task AddDepositsAsync(MemberDepositPaymentVM result, MemberSettlementData data, Map_General map, string branch)
    {
        var asOf = DateOnly.FromDateTime(result.Date);
        var daily = await work.DepositInterest.CutoverAsync(branch,asOf) != null;
        var classifications=daily ? await work.DepositInterest.ActiveRulesAsync(branch,asOf) : EcsProductRules.Empty;
        var streams = daily ? (await work.DepositInterest.StreamsAsync(branch,result.MemberId))
            .Where(c => c.Product == "D").ToDictionary(c => c.Account_Id) : null;
        var events = streams == null ? null : (await work.DepositInterest.EventsAsync(branch,
            streams.Values.Select(c => c.Stream_Id).ToArray(),asOf)).ToLookup(e => e.Stream_Id);
        foreach (var group in data.DepositRows.GroupBy(t => t.Deposit_Id).OrderBy(g => g.Key))
        {
            var balance = Money(group.Sum(t => t.Receipt_Amount - t.Paid_Amount));
            var byPeriod = group.GroupBy(t => t.Pble_Master_Id).OrderBy(period => period.Key)
                .Select(period => new { Period = period.Key,
                    Balance = Money(period.Sum(t => t.Interest_Calculated_Amount - t.Interest_Paid_Amount)) }).ToList();
            var booked = byPeriod.Sum(period => period.Balance);
            var penal = Money(group.Sum(t => t.Penal_Interest_Calculated_Amount - t.Penal_Interest_Received_Amount));
            var product = data.DepositTypes.Find(d => d.Deposit_Id == group.Key);
            if (product == null || balance < 0 || byPeriod.Any(period => period.Balance < 0) || penal < 0)
            {
                if (balance != 0 || byPeriod.Any(period => period.Balance != 0) || penal != 0)
                    result.Blockers.Add($"Review member deposit {group.Key} and its balances.");
                continue;
            }
            var name = product.Deposit_Name ?? $"Member deposit {group.Key}";
            if (balance > 0)
                result.Lines.Add(new(MemberSettlementKind.Deposit, group.Key, product.Led_Id, name, false, balance));
            if (penal > 0)
                result.Lines.Add(new(MemberSettlementKind.DepositPenal, group.Key, product.PI_Led_Id ?? 0, name + " penal interest", true, penal));

            bool familyWelfare = group.Key == map.FamilyWelfareDepsitDM_Id;
            bool thrift = group.Key == map.ThriftDeposit_DMId;
            if (daily && classifications.MemberExempt(branch,result.MemberId,group.Key,asOf,asOf,group,
                data.Rates.Where(r=>r.Deposit_Id==group.Key),streams!.ContainsKey(group.Key))) continue;
            var rates = data.Rates.Where(r => r.Deposit_Id == group.Key)
                .Select(r => new Rate(r.Wef!.Value.ToDateTime(TimeOnly.MinValue), (decimal)r.Interest_Rate)).ToList();
            var depositRate = (decimal)product.Percentage_Towards_Deposit;
            var schemeRate = (decimal)product.Percentage_Towards_Other_Ledger;
            var splitTotal = depositRate + schemeRate;
            // Branches store the split as rate points (e.g. 2 + 2 at 4%) or as shares of 100.
            var validSplit = false;
            if (familyWelfare && (balance > 0 || booked > 0))
            {
                var annualRate = rates.LastOrDefault(rate => rate.From <= result.Date)?.Annual;
                validSplit = depositRate >= 0 && schemeRate >= 0 && splitTotal > 0
                    && (splitTotal == annualRate || splitTotal == 100)
                    && (schemeRate == 0 || product.Other_Led_Id > 0 && data.Ledgers.Contains(product.Other_Led_Id));
                if (!validSplit)
                    result.Blockers.Add($"{name}: check the branch interest split and family welfare scheme ledger.");
            }
            var balances = group.Select(t => new BalanceChange(t.Trn_Date.Date, (decimal)t.Receipt_Amount - (decimal)t.Paid_Amount)).ToList();
            var last = group.Max(t => t.Interest_Calculated_Date);
            var fresh = 0m;
            if (streams != null && (balance > 0 || booked > 0))
            {
                if (!streams.TryGetValue(group.Key,out var c))
                    throw new EcsRecoveryException($"Missing reviewed member deposit coverage for {name}.");
                EcsDepositInterestHandler.ValidateStream(c,asOf);
                var rule = MemberDepositRule.Read(c,product.Interest_Calculation_Period);
                var steps = EcsDailyDepositInterest.Member(rule,c,group,
                    data.Rates.Where(r => r.Deposit_Id == group.Key),asOf).ToList();
                var paid = group.Where(t => DateOnly.FromDateTime(t.Trn_Date) >= c.Opening_Date)
                    .Sum(t => (decimal)t.Interest_Paid_Amount);
                var pos = EcsDailyDepositInterest.MemberPosition(c,events![c.Stream_Id],asOf,paid,steps,true);
                if (pos.Due != booked+pos.Fresh) throw new EcsRecoveryException($"Reconcile {name} before settlement.");
                fresh = pos.Fresh;
            }
            else if (balance > 0 && (product.Interest_Led_id > 0 || thrift || familyWelfare || rates.Count > 0))
            {
                fresh = Accrue(result, name, balances, rates, last, roundEachPeriodToRupees: thrift || familyWelfare);
            }
            if (booked + fresh == 0) continue;

            foreach (var period in byPeriod.Where(period => period.Balance > 0))
                result.Lines.Add(new(MemberSettlementKind.DepositInterest, group.Key, product.Interest_Led_id,
                    name + " unpaid interest", false, period.Balance, PeriodId: period.Period));
            if (fresh > 0)
                result.Lines.Add(new(MemberSettlementKind.DepositInterest, group.Key, product.Interest_Led_id,
                    name + " interest to settlement", false, 0, fresh));
            if (!validSplit || schemeRate == 0) continue;

            // Split the total once. The scheme gets the odd rupee even when some interest
            // was booked earlier. Attribute the rounding difference to the fresh portion.
            decimal SchemeShare(decimal interest) => schemeRate == splitTotal ? interest
                : Math.Min(interest, Math.Round(interest * schemeRate / splitTotal, MidpointRounding.AwayFromZero));
            var allocation = SchemeShare(booked + fresh);
            var schemeBooked = SchemeShare(booked);
            // Pass the member's share through the deposit: received from interest, then paid out.
            var memberBooked = booked - schemeBooked;
            var memberFresh = booked + fresh - allocation - memberBooked;
            if (memberBooked + memberFresh > 0)
            {
                result.Lines.Add(new(MemberSettlementKind.WelfareShareReceived, group.Key, product.Led_Id,
                    "FWD interest to deposit", true, memberBooked, memberFresh));
                result.Lines.Add(new(MemberSettlementKind.WelfareSharePaid, group.Key, product.Led_Id,
                    "FWD interest to member", false, memberBooked, memberFresh));
            }
            if (allocation > 0)
                result.Lines.Add(new(MemberSettlementKind.WelfareAllocation, group.Key, product.Other_Led_Id,
                    "Family welfare scheme", true, schemeBooked, allocation - schemeBooked));
        }
    }

    private static void AddSavings(MemberDepositPaymentVM result, MemberSettlementData data, List<SBCA_Master> accounts)
    {
        var savingsRows = data.LedgerRows.Where(t => t.Trn_Type == 7 || (t.Acc_Id > 0 && t.Trn_Type == 3 && t.PbleMaster_Id == 0))
            .ToLookup(t => t.Acc_Id);
        foreach (var missing in savingsRows.Where(group => accounts.All(a => a.Acc_Id != group.Key)))
        {
            if (Money(missing.Sum(t => t.Rpt_Amt - t.Pmt_Amt)) != 0 || Money(missing.Sum(t => t.IntCalc_Amt - t.IntPaid_Amt)) != 0)
                result.Blockers.Add($"Savings account {missing.Key} needs review before cancellation.");
        }
        var rates = data.SavingsRates.Select(rate => new Rate(rate.ToDate.Date, (decimal)rate.ROI_Pble)).ToList();
        foreach (var account in accounts)
        {
            var rows = savingsRows[account.Acc_Id].ToList();
            var balance = Money(rows.Where(t => t.Trn_Type == 7).Sum(t => t.Rpt_Amt - t.Pmt_Amt));
            var booked = Money(rows.Sum(t => t.IntCalc_Amt - t.IntPaid_Amt));
            if (balance == 0 && booked == 0 && account.Acc_Status == 2) continue;
            var scheme = data.SavingsSchemes.Find(s => s.Scheme_Id == account.Scheme_Id);
            var name = $"Savings {account.Acc_No ?? account.Acc_Id.ToString()}";
            if (scheme == null || balance < 0 || booked < 0 || account.Acc_Status == 2)
            {
                result.Blockers.Add($"{name}: review the savings account, its balances and scheme.");
                continue;
            }
            if (balance > 0)
                result.Lines.Add(new(MemberSettlementKind.Savings, account.Acc_Id, scheme.SBCA_Led_Id, name, false, balance));
            var changes = rows.Where(t => t.Trn_Type == 7).Select(t =>
                new BalanceChange(t.Trn_Date.Date, (decimal)t.Rpt_Amt - (decimal)t.Pmt_Amt)).ToList();
            var fresh = balance > 0 && scheme.SBCA_Int_Led_Id > 0
                ? Accrue(result, name, changes, rates, rows.Max(t => t.IntCalc_Date)) : 0;
            if (booked + fresh > 0)
                result.Lines.Add(new(MemberSettlementKind.SavingsInterest, account.Acc_Id, scheme.SBCA_Int_Led_Id,
                    name + " interest", false, booked, fresh));
        }
    }

    private async Task AddLoansAsync(MemberDepositPaymentVM result, string branch, HashSet<decimal> secured)
    {
        var accounts = await Repository.GetLoanAccountsAsync(result.MemberId, branch, result.Date);
        var candidates = await work.EcsLoanRecovery.GetCandidateLoansAsync(result.MemberId, branch);
        var ids = accounts.Select(loan => loan.Loan_Id).ToList();
        var rows = (await work.EcsLoanRecovery.GetLoanTrnRowsAsync(ids, branch, result.Date)).ToLookup(t => t.Loan_Id);
        var rates = (await work.EcsLoanRecovery.GetRoiRowsAsync(ids, branch, result.Date)).ToLookup(r => r.Loan_Id);
        foreach (var account in accounts)
        {
            var name = $"Loan {account.Loan_No ?? account.Loan_Id.ToString()}";
            var loan = candidates.Find(l => l.Loan_Id == account.Loan_Id);
            if (loan == null || secured.Contains(account.Loan_Id))
            {
                result.Blockers.Add($"{name}: use the loan's existing closure and security release process first.");
                continue;
            }
            var ledger = rows[loan.Loan_Id].ToList();
            if (ledger.Count == 0 || account.Roi < 0 || account.Pi < 0)
            {
                result.Blockers.Add($"{name}: review the posted transactions and interest rates.");
                continue;
            }
            EcsLoanDuesCalculator.FillBalances(loan, ledger,
                rates[loan.Loan_Id].Select(r => new EcsRateEvent(r.Roi_Wef, r.Roi, r.Pi)).ToList(), result.Date);
            // Some legacy final receipts recorded the application date only on the master.
            // Principal repayment alone never clears either accrued interest head.
            if (loan.TotalDisbursed > 0 && loan.TotalDisbursed == loan.TotalPrlCollection)
            {
                var payoff = ledger.Where(t => t.PrlColl_Amt > 0).Max(t => t.Trn_Date.Date);
                var settledInterest = account.LastIntApplication_Date?.Date == payoff && loan.IntOverdue == 0
                    && ledger.Any(t => t.Trn_Date.Date == payoff && t.IntColl_Amt > 0);
                if (settledInterest) loan.IntNow = 0;

                // A legacy payoff without any penal history must not restart penal
                // accrual from disbursement. Preserve independent penal assessments.
                var noPenalHistory = account.LastPIApplication_Date == null && ledger.All(t =>
                    t.PICalc_Date == null && t.PICalc_Amt == 0 && t.PIColl_Amt == 0);
                var settledPenal = account.LastPIApplication_Date?.Date == payoff && loan.PIOverdue == 0
                    && ledger.Any(t => t.Trn_Date.Date == payoff && t.PIColl_Amt > 0);
                if (settledPenal || (settledInterest && noPenalHistory)) loan.PINow = 0;
            }

            Add(MemberSettlementKind.LoanPrincipal, loan.PrlLed_Id, name + " principal", loan.PrlOutstanding, 0);
            Add(MemberSettlementKind.LoanInterest, loan.IntLed_Id, name + " interest", loan.IntOverdue, loan.IntNow);
            Add(MemberSettlementKind.LoanPenal, loan.PILed_Id, name + " penal interest", loan.PIOverdue, loan.PINow);

            void Add(MemberSettlementKind kind, decimal ledgerId, string label, double booked, double fresh)
            {
                if (Money(booked) + Money(fresh) > 0)
                    result.Lines.Add(new(kind, loan.Loan_Id, ledgerId, label, true, Money(booked), Money(fresh)));
            }
        }
    }

    private sealed record Rate(DateTime From, decimal Annual);
    private sealed record BalanceChange(DateTime Date, decimal Amount);

    private static decimal Accrue(MemberDepositPaymentVM result, string name, List<BalanceChange> changes,
        List<Rate> rates, DateTime? appliedThrough, bool roundEachPeriodToRupees = false)
    {
        var movements = changes.Where(change => change.Amount != 0).GroupBy(change => change.Date)
            .ToDictionary(group => group.Key, group => group.Sum(change => change.Amount));
        if (movements.Count == 0) return 0;
        var start = appliedThrough?.Date ?? movements.Keys.Min();
        if (start >= result.Date) return 0;
        var balance = movements.Where(change => change.Key <= start).Sum(change => change.Value);
        var date = start;
        var total = 0m;
        var boundaries = movements.Keys.Concat(rates.Select(r => r.From)).Where(d => d > start && d < result.Date)
            .Append(result.Date).Distinct().Order();
        foreach (var end in boundaries)
        {
            var rate = rates.LastOrDefault(r => r.From <= date);
            if (balance > 0 && (rate == null || rate.Annual < 0))
            {
                result.Blockers.Add($"{name}: the interest rate effective on {date:dd MMM yyyy} is missing or invalid.");
                return 0;
            }
            if (balance > 0 && rate != null)
            {
                var interest = balance * rate.Annual * (end - date).Days / 36500;
                total += roundEachPeriodToRupees ? Math.Round(interest, MidpointRounding.AwayFromZero) : interest;
            }
            balance += movements.GetValueOrDefault(end);
            date = end;
        }
        return roundEachPeriodToRupees ? total : Money(total);
    }

    private static decimal Money(double value) => Money((decimal)value);
    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
