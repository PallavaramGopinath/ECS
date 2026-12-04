using System.Globalization;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Builds the personal register to members (report 84) and for the society (report 85, plus
    /// <see cref="AddLoanPositions"/>) for Print PDF and Download Excel from the movements the RDLC port already loads (<c>ReportsMemberRepository.GetRegisterMovementsAsync</c>). Pure, no DB access, so the
    /// figures can be checked by hand against SQL.
    /// <list type="bullet">
    /// <item>An account appears when it has an opening balance (principal, interest or penal) or moved in the period;
    /// a member with no such account is left out.</item>
    /// <item>Rows of one account with the same date and voucher merge into one ledger line. Rows without a voucher join
    /// that day's salary recovery line (or first voucher line), so a loan's demand interest and the recovery of the
    /// same day print together, while a payment on another voucher that day prints on its own line. All-zero lines are
    /// dropped.</item>
    /// <item>Receipts raise share capital, deposits, RD, FD and suspense creditors; loans and suspense debtors run the
    /// other way.</item>
    /// <item>RD and FD interest paid beyond what has been credited counts as credited that day, because refunds pay it
    /// at closure without crediting it first.</item>
    /// <item>The month table counts money only: receipts split by whether the voucher is a recovery appropriation
    /// (salary, Voc_Type 2), and payments to the member (principal paid out plus deposit interest and dividend
    /// paid).</item>
    /// </list>
    /// </summary>
    public static class PersonalRegisterBuilder
    {
        private const double Nil = 0.005;
        private const int SalaryRecovery = 2;

        public static PersonalRegisterStatement Build(IEnumerable<PersonalRegisterMember> members,
            IReadOnlyDictionary<decimal, PersonalRegisterMember> sureties, IReadOnlyDictionary<decimal, double> shareCapital,
            IEnumerable<PersonalRegisterMovement> movements, DateTime from, DateTime to)
        {
            DateTime periodFrom = from.Date, periodEnd = to.Date.AddDays(1);
            var byMember = movements.Where(m => m.Trn_Date < periodEnd).ToLookup(m => m.Mem_Id);
            var statement = new PersonalRegisterStatement();
            foreach (var member in members)
            {
                var rows = byMember[member.Mem_Id].ToList();
                // Vouchers that disbursed a loan in the period: repaying another loan with one is a renewal.
                var disbursing = rows.Where(m => m.Module == "LOAN" && m.Trn_Date >= periodFrom && m.Pmt > 0)
                                     .Select(m => (m.AccountKey, Voucher: m.Voc_No?.Trim())).Where(d => !string.IsNullOrEmpty(d.Voucher)).ToList();
                var accounts = rows.GroupBy(m => (m.Module, m.AccountKey))
                                   .Select(g => Account(g.Key.Module, g.Key.AccountKey, g.ToList(), periodFrom, disbursing))
                                   .OfType<PersonalRegisterAccount>()
                                   .OrderBy(a => ModuleOrder(a.Module))
                                   .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                                   .ThenBy(a => NumericOrder(a.AccNo).Numeric ? 0 : 1).ThenBy(a => NumericOrder(a.AccNo).Value)
                                   .ThenBy(a => a.AccNo, StringComparer.Ordinal).ThenBy(a => a.AccountKey)
                                   .ToList();
                if (accounts.Count == 0) continue;

                PersonalRegisterMember? surety = null;
                if (member.SuretyMem_Id > 0) sureties.TryGetValue(member.SuretyMem_Id, out surety);
                // Some members point at a blank placeholder row (no number, no name): that is no surety.
                if (surety != null && string.IsNullOrWhiteSpace(surety.MemberNo) && string.IsNullOrWhiteSpace(surety.MemberName)) surety = null;
                statement.Members.Add(new PersonalRegisterStatementMember
                {
                    Mem_Id = member.Mem_Id,
                    MemberNo = member.MemberNo?.Trim(),
                    PerNo = member.PerNo?.Trim(),
                    MemberName = member.MemberName?.Trim(),
                    TokenNo = member.TokenNo?.Trim(),
                    OfficeName = member.OfficeName?.Trim(),
                    SuretyMemberNo = surety?.MemberNo?.Trim(),
                    SuretyPerNo = surety?.PerNo?.Trim(),
                    SuretyName = surety?.MemberName?.Trim(),
                    SuretyShareCapital = surety == null ? null : Round(shareCapital.GetValueOrDefault(surety.Mem_Id)),
                    SuretyMem_Id = surety?.Mem_Id ?? 0,
                    Accounts = accounts,
                    Months = Months(rows.Where(m => m.Trn_Date >= periodFrom))
                });
            }
            return statement;
        }

        /// <summary>
        /// Report 85: adds the loan position as on the to-date to each member of a built statement: the member's own
        /// open loans, the surety's, and those of the members who name this member as surety. A loan is open while its
        /// principal outstanding, interest due or penal due is above nil. Overdue and due figures never go below nil,
        /// as in TSIS, and principal overdue never exceeds the principal outstanding.
        /// </summary>
        public static void AddLoanPositions(PersonalRegisterStatement statement, IEnumerable<PersonalRegisterMember> dependants,
            IEnumerable<PersonalRegisterLoanTotals> loans)
        {
            var open = loans.Select(Position).Where(p => p.Outstanding >= Nil || p.InterestDue >= Nil || p.PenalDue >= Nil)
                            .ToLookup(p => p.Mem_Id);
            var bySurety = dependants.Where(d => !string.IsNullOrWhiteSpace(d.MemberNo) || !string.IsNullOrWhiteSpace(d.MemberName))
                                     .ToLookup(d => d.SuretyMem_Id);
            List<PersonalRegisterLoanPosition> Of(decimal memId, string? memberNo, string? memberName) =>
                open[memId].OrderBy(p => p.SanctionDate).ThenBy(p => p.LoanNo, StringComparer.Ordinal)
                           .Select(p => { p.MemberNo = memberNo; p.MemberName = memberName; return p; }).ToList();

            foreach (var member in statement.Members)
            {
                member.MemberLoans = Of(member.Mem_Id, member.MemberNo, member.MemberName);
                member.SuretyLoans = member.SuretyMem_Id > 0 && member.SuretyMem_Id != member.Mem_Id
                    ? Of(member.SuretyMem_Id, member.SuretyMemberNo, member.SuretyName) : new();
                member.SuretyFor = bySurety[member.Mem_Id].Where(d => d.Mem_Id != member.Mem_Id)
                    .OrderBy(d => d.MemberNo, StringComparer.Ordinal)
                    .Select(d => new PersonalRegisterDependant { Mem_Id = d.Mem_Id, MemberNo = d.MemberNo?.Trim(), MemberName = d.MemberName?.Trim() })
                    .ToList();
                member.GuaranteedLoans = member.SuretyFor.SelectMany(d => Of(d.Mem_Id, d.MemberNo, d.MemberName)).ToList();
            }
        }

        private static PersonalRegisterLoanPosition Position(PersonalRegisterLoanTotals t)
        {
            var outstanding = Round(t.Disbursed - t.PrincipalCollected);
            return new PersonalRegisterLoanPosition
            {
                Mem_Id = t.Mem_Id,
                Loan_Id = t.Loan_Id,
                LoanNo = t.Loan_No?.Trim(),
                SchemeName = t.SchemeName?.Trim(),
                SanctionDate = t.SanctionDate,
                Period = t.Period,
                Instalment = Round(t.Instalment),
                Disbursed = Round(t.Disbursed),
                Outstanding = outstanding,
                Demanded = t.Demanded,
                // Some loans have more principal scheduled than was disbursed; what is overdue cannot exceed what is owed.
                PrincipalOverdue = Math.Min(Math.Max(0, Round(t.PrincipalScheduled - t.PrincipalCollected)), Math.Max(0, outstanding)),
                InterestDue = Math.Max(0, Round(t.InterestCharged - t.InterestCollected)),
                PenalDue = Math.Max(0, Round(t.PenalCharged - t.PenalCollected))
            };
        }

        /// <summary>
        /// An account's ledger lines in the period: one per date and voucher, in posting order. Rows without a voucher
        /// (loan demand interest, interest credited, penal charged) join that date's salary recovery line, or else its
        /// first voucher line, so a demand and the recovery of the same day still print together.
        /// </summary>
        private static IEnumerable<(DateTime Date, List<PersonalRegisterMovement> Rows)> Entries(IEnumerable<PersonalRegisterMovement> rows)
        {
            foreach (var day in rows.GroupBy(m => m.Trn_Date.Date).OrderBy(d => d.Key))
            {
                var ordered = day.OrderBy(m => m.Trn_SlNo).ToList();
                var loose = ordered.Where(m => string.IsNullOrWhiteSpace(m.Voc_No)).ToList();
                // GroupBy keeps first-appearance order, so the lines follow posting order.
                var byVoucher = ordered.Where(m => !string.IsNullOrWhiteSpace(m.Voc_No))
                                       .GroupBy(m => m.Voc_No!.Trim(), StringComparer.Ordinal)
                                       .Select(g => g.ToList()).ToList();
                if (byVoucher.Count == 0)
                {
                    yield return (day.Key, loose);
                    continue;
                }
                var host = byVoucher.FirstOrDefault(g => g.Any(m => m.Voc_Type == SalaryRecovery)) ?? byVoucher[0];
                host.InsertRange(0, loose);
                foreach (var entry in byVoucher) yield return (day.Key, entry);
            }
        }

        /// <summary>Interest paid on a day beyond the balance credited so far and that day's credit.</summary>
        private static double Unfunded(double balance, double credited, double paid) => Math.Max(0, Round(paid - (balance + credited)));

        private static int ModuleOrder(string module) => module switch
        {
            "SC" => 1, "DEP" => 2, "RD" => 3, "FD" => 4, "DUEBY" => 5, "LOAN" => 6, "DUETO" => 7, _ => 9
        };

        private static bool RaisedByReceipts(string module) => module is "SC" or "DEP" or "RD" or "FD" or "DUEBY";

        private static PersonalRegisterAccount? Account(string module, decimal key, List<PersonalRegisterMovement> rows, DateTime periodFrom,
            List<(decimal AccountKey, string? Voucher)> disbursing)
        {
            bool raises = RaisedByReceipts(module);
            // RD and FD refunds pay the interest at closure without crediting it first (331 of 608 RDs in branch 1429).
            // Interest paid beyond what is credited is taken as credited that day, so interest payable never goes below
            // nil and a refunded deposit closes.
            bool creditsOnPayment = module is "RD" or "FD";
            var before = rows.Where(m => m.Trn_Date < periodFrom).ToList();
            double prl = Round(before.Sum(m => raises ? m.Rpt - m.Pmt : m.Pmt - m.Rpt));
            double interest = 0;
            foreach (var day in before.GroupBy(m => m.Trn_Date.Date).OrderBy(d => d.Key))
            {
                double ic = Round(day.Sum(m => m.IntCalc)), ip = Round(day.Sum(m => m.IntPaid));
                if (creditsOnPayment) ic = Round(ic + Unfunded(interest, ic, ip));
                interest = Round(interest + ic - ip);
            }
            double penal = Round(before.Sum(m => m.PICalc - m.PIPaid));
            var account = new PersonalRegisterAccount
            {
                Section = raises ? PersonalRegisterSection.Deposits : PersonalRegisterSection.Loans,
                Module = module,
                AccountKey = key,
                Name = rows.Select(r => r.Acc_Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)),
                AccNo = rows.Select(r => r.Acc_No?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)),
                Opening = prl, IntOpening = interest, PenOpening = penal
            };
            var renewalVouchers = disbursing.Where(d => d.AccountKey != key).Select(d => d.Voucher!).ToHashSet(StringComparer.Ordinal);

            foreach (var (date, list) in Entries(rows.Where(m => m.Trn_Date >= periodFrom)))
            {
                double rpt = Round(list.Sum(m => m.Rpt)), pmt = Round(list.Sum(m => m.Pmt));
                double ic = Round(list.Sum(m => m.IntCalc)), ip = Round(list.Sum(m => m.IntPaid));
                double pc = Round(list.Sum(m => m.PICalc)), pp = Round(list.Sum(m => m.PIPaid));
                if (new[] { rpt, pmt, ic, ip, pc, pp }.All(a => Math.Abs(a) < Nil)) continue;
                if (creditsOnPayment) ic = Round(ic + Unfunded(interest, ic, ip));

                prl = Round(prl + (raises ? rpt - pmt : pmt - rpt));
                interest = Round(interest + ic - ip);
                penal = Round(penal + pc - pp);

                var money = list.Where(m => m.Rpt != 0 || m.Pmt != 0 || m.IntPaid != 0 || m.PIPaid != 0).ToList();
                bool salary = money.Any(m => m.Voc_Type == SalaryRecovery);
                bool cash = !salary && money.Any(m => m.Voc_Rpt_No?.Trim().StartsWith("C", StringComparison.OrdinalIgnoreCase) == true);
                var vouchers = list.Select(m => m.Voc_No?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).Distinct().ToList();
                bool closedNow = Math.Abs(prl) < Nil && (rpt != 0 || pmt != 0);
                bool renewal = module == "LOAN" && closedNow && rpt > 0 && vouchers.Any(renewalVouchers.Contains);

                account.Lines.Add(new PersonalRegisterLine
                {
                    Date = date,
                    Particulars = Particulars(module, salary, cash, closedNow, renewal, rpt, pmt, ic, ip, pc, pp),
                    Voucher = vouchers.Count == 0 ? null : string.Join(", ", vouchers),
                    Received = rpt, Paid = pmt, Balance = prl,
                    IntAccrued = ic, IntSettled = ip, IntBalance = interest,
                    PenAccrued = pc, PenSettled = pp, PenBalance = penal
                });
            }

            var lines = account.Lines;
            bool hasOpening = Math.Abs(account.Opening) >= Nil || Math.Abs(account.IntOpening) >= Nil || Math.Abs(account.PenOpening) >= Nil;
            if (lines.Count == 0 && !hasOpening) return null;

            account.Received = Round(lines.Sum(l => l.Received));
            account.Paid = Round(lines.Sum(l => l.Paid));
            account.Closing = prl;
            account.IntAccrued = Round(lines.Sum(l => l.IntAccrued));
            account.IntSettled = Round(lines.Sum(l => l.IntSettled));
            account.IntClosing = interest;
            account.PenAccrued = Round(lines.Sum(l => l.PenAccrued));
            account.PenSettled = Round(lines.Sum(l => l.PenSettled));
            account.PenClosing = penal;
            account.Closed = module is "LOAN" or "RD" or "FD" && Math.Abs(prl) < Nil && Math.Abs(interest) < Nil && Math.Abs(penal) < Nil;
            return account;
        }

        /// <summary>What a ledger line says, from what moved and how: salary recovery, cash or transfer.</summary>
        private static string Particulars(string module, bool salary, bool cash, bool closedNow, bool renewal,
            double rpt, double pmt, double ic, double ip, double pc, double pp)
        {
            string Mode(string inCash, string byTransfer) => salary ? "Salary recovery" : cash ? inCash : byTransfer;
            switch (module)
            {
                case "LOAN":
                    if (pmt > 0) return "Loan disbursed";
                    if (rpt > 0) return renewal ? "Closed on renewal" : Mode("Cash repayment", "Repayment by transfer") + (closedNow ? ", closed" : "");
                    if (ip > 0 || pp > 0) return Mode("Cash receipt", "Receipt by transfer");
                    if (ic > 0) return "Interest charged";
                    if (pc > 0) return "Penal charged";
                    break;
                case "DUEBY":
                case "DUETO":
                    if (rpt > 0) return Mode("Cash receipt", "Receipt by transfer");
                    if (pmt > 0) return cash ? "Cash payment" : "Payment by transfer";
                    break;
                default:
                    if (pmt > 0) return closedNow ? "Refunded, closed" : module == "SC" ? "Share refund" : "Withdrawn";
                    if (rpt > 0) return Mode("Cash receipt", "Receipt by transfer");
                    if (ip > 0) return module == "SC" ? "Dividend paid" : "Interest paid";
                    if (pp > 0) return "Penal received";
                    if (ic > 0) return module == "SC" ? "Dividend declared" : "Interest credited";
                    if (pc > 0) return "Penal charged";
                    break;
            }
            return "Adjustment";
        }

        private static List<PersonalRegisterMonth> Months(IEnumerable<PersonalRegisterMovement> rows)
        {
            var months = new SortedDictionary<DateTime, PersonalRegisterMonth>();
            foreach (var m in rows)
            {
                bool loan = !RaisedByReceipts(m.Module);
                // Loan interest and penal are paid by the member; deposit interest and dividend are paid to them.
                double principalIn = m.Rpt, interestIn = loan ? m.IntPaid + m.PIPaid : m.PIPaid;
                double paidOut = m.Pmt + (loan ? 0 : m.IntPaid);
                if (principalIn == 0 && interestIn == 0 && paidOut == 0) continue;

                var key = new DateTime(m.Trn_Date.Year, m.Trn_Date.Month, 1);
                if (!months.TryGetValue(key, out var month)) months[key] = month = new PersonalRegisterMonth { Month = key };
                if (m.Voc_Type == SalaryRecovery)
                {
                    if (loan) month.SalaryPrincipal += principalIn; else month.SalaryDeposits += principalIn;
                    month.SalaryInterest += interestIn;
                }
                else month.OtherReceipts += principalIn + interestIn;
                month.PaidToMember += paidOut;
            }
            foreach (var month in months.Values)
            {
                month.SalaryDeposits = Round(month.SalaryDeposits);
                month.SalaryPrincipal = Round(month.SalaryPrincipal);
                month.SalaryInterest = Round(month.SalaryInterest);
                month.OtherReceipts = Round(month.OtherReceipts);
                month.PaidToMember = Round(month.PaidToMember);
            }
            return months.Values.Where(m => new[] { m.SalaryTotal, m.OtherReceipts, m.PaidToMember }.Any(a => Math.Abs(a) >= Nil)).ToList();
        }

        // Account numbers mix widths ("201616", "1003651"); order them by value, keeping the printed text.
        private static (bool Numeric, ulong Value) NumericOrder(string? number) =>
            ulong.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? (true, value) : (false, 0);

        private static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
