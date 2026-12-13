using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Shapes the dashboard repository's flat rows into <see cref="SocietyDashboardVM"/>. Balances follow the
    /// CLAUDE.md rules: loan principal outstanding = Σ Disb_Amt − Σ PrlColl_Amt from loan_trn (never San_Amt);
    /// cash, bank, income and expenditure are the ledger closing balances of the Accounts statement. Never writes.
    /// </summary>
    public class SocietyDashboardHandler : ISocietyDashboardHandler
    {
        readonly IUnitOfWork _unitOfWork;

        public SocietyDashboardHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        // A balance under half a rupee is treated as nil (double sums leave paise-level noise).
        private const double Nil = 0.5;
        private const int IncomeFinalId = 3;
        private const int ExpenditureFinalId = 4;

        public async Task<SocietyDashboardVM> GetAsync(string brCode, decimal yrId, DateTime yearStart, DateTime businessDay)
        {
            var asOn = businessDay.Date;
            var vm = new SocietyDashboardVM { BusinessDay = asOn, YearStart = yearStart.Date };
            var repo = _unitOfWork.SocietyDashboard;

            await LoadMembersAsync(vm, repo, brCode, asOn);
            await LoadLoansAsync(vm, repo, brCode, yearStart.Date, asOn);
            await LoadDemandRecoveryAsync(vm, repo, brCode, yearStart.Date);
            await LoadDepositsAsync(vm, repo, brCode, asOn);
            await LoadAccountsAsync(vm, repo, brCode, yrId, yearStart.Date, asOn);

            return vm;
        }

        private static string MemberTypeName(int memberType) => memberType switch
        {
            1 => "A-Class Members",
            2 => "Associate Members",
            4 => "Staff",
            _ => "Others"
        };

        private static int MemberTypeOrder(int memberType) => memberType switch { 1 => 0, 2 => 1, 4 => 2, _ => 3 };

        private static async Task LoadMembersAsync(SocietyDashboardVM vm, ISocietyDashboardRepository repo, string brCode, DateTime asOn)
        {
            var counts = await repo.GetMemberCountsAsync(brCode);
            vm.ExpiredMembers = counts.Where(c => c.IsExpired).Sum(c => c.Members);
            vm.ActiveMembers = counts.Where(c => !c.IsExpired && c.MemberStatus == 1).Sum(c => c.Members);
            vm.InactiveMembers = counts.Where(c => !c.IsExpired && c.MemberStatus == 2).Sum(c => c.Members);

            var shares = await repo.GetShareCapitalByTypeAsync(brCode, asOn);
            vm.ShareCapital = shares.Sum(s => s.Amount);

            vm.MemberTypes = counts.Select(c => c.MemberType)
                .Concat(shares.Select(s => s.Key))
                .GroupBy(MemberTypeName)
                .Select(g => new DashboardMemberType
                {
                    MemberType = g.Min(),
                    Name = g.Key,
                    Members = counts.Where(c => MemberTypeName(c.MemberType) == g.Key).Sum(c => c.Members),
                    ShareCapital = shares.Where(s => MemberTypeName(s.Key) == g.Key).Sum(s => s.Amount)
                })
                .Where(t => t.Members > 0 || Math.Abs(t.ShareCapital) >= Nil)
                .OrderBy(t => MemberTypeOrder(t.MemberType))
                .ToList();

            var ledgerRows = await repo.GetMemberLedgerRowsAsync(brCode, asOn);
            vm.MemberLedgers = ledgerRows
                .GroupBy(r => new { r.TrnType, r.LedgerId, r.LedgerName })
                .Select(g =>
                {
                    var dueBy = g.Key.TrnType == 1;
                    double Balance(double receipts, double payments) => dueBy ? payments - receipts : receipts - payments;
                    return new DashboardMemberLedger
                    {
                        Kind = dueBy ? "Due By" : "Due To",
                        LedgerId = g.Key.LedgerId,
                        LedgerName = g.Key.LedgerName,
                        Members = g.Count(r => Math.Abs(Balance(r.Receipts, r.Payments)) >= Nil),
                        Receipts = g.Sum(r => r.Receipts),
                        Payments = g.Sum(r => r.Payments),
                        Balance = Balance(g.Sum(r => r.Receipts), g.Sum(r => r.Payments))
                    };
                })
                .Where(l => l.Members > 0 || Math.Abs(l.Balance) >= Nil)
                .OrderBy(l => l.Kind).ThenByDescending(l => Math.Abs(l.Balance))
                .ToList();
        }

        private static async Task LoadLoansAsync(SocietyDashboardVM vm, ISocietyDashboardRepository repo, string brCode, DateTime yearStart, DateTime asOn)
        {
            var names = (await repo.GetLoanSchemeNamesAsync(brCode))
                .GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Name);
            string Name(long id) => names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : $"Scheme {id}";

            var loans = await repo.GetLoanBalancesAsync(brCode, asOn);
            vm.LoanSchemes = loans
                .GroupBy(l => l.SchemeId)
                .Select(g => new DashboardLoanScheme
                {
                    SchemeId = g.Key,
                    SchemeName = Name(g.Key),
                    LiveLoans = g.Count(l => l.Outstanding >= Nil),
                    Disbursed = g.Sum(l => l.Disbursed),
                    Outstanding = g.Sum(l => l.Outstanding)
                })
                .Where(s => s.LiveLoans > 0 || Math.Abs(s.Outstanding) >= Nil)
                .OrderByDescending(s => s.Outstanding)
                .ToList();
            vm.LiveLoans = vm.LoanSchemes.Sum(s => s.LiveLoans);
            vm.LoanOutstanding = vm.LoanSchemes.Sum(s => s.Outstanding);

            var flow = await repo.GetLoanFlowAsync(brCode, yearStart, asOn);

            // One point per month from the year start to the business day, empty months included.
            var months = new List<DashboardMonthFlow>();
            for (var m = new DateTime(yearStart.Year, yearStart.Month, 1); m <= asOn; m = m.AddMonths(1))
            {
                var rows = flow.Where(f => f.Year == m.Year && f.Month == m.Month).ToList();
                months.Add(new DashboardMonthFlow
                {
                    Month = m,
                    Disbursed = rows.Sum(r => r.Disbursed),
                    PrincipalCollected = rows.Sum(r => r.Principal),
                    InterestCollected = rows.Sum(r => r.Interest + r.Iod + r.Penal)
                });
            }
            vm.LoanFlow = months;

            List<DashboardCollection> Collections(IEnumerable<DashboardFlowRow> rows) => rows
                .GroupBy(r => r.SchemeId)
                .Select(g => new DashboardCollection
                {
                    SchemeId = g.Key,
                    SchemeName = Name(g.Key),
                    Principal = g.Sum(r => r.Principal),
                    Interest = g.Sum(r => r.Interest),
                    Iod = g.Sum(r => r.Iod),
                    Penal = g.Sum(r => r.Penal)
                })
                .Where(c => c.Total >= Nil)
                .OrderByDescending(c => c.Total)
                .ToList();

            vm.CollectionThisYear = Collections(flow);
            vm.CollectionThisMonth = Collections(flow.Where(f => f.Year == asOn.Year && f.Month == asOn.Month));
        }

        /// <summary>
        /// Posted demands due in the financial year. Arrears = total demand − current demand, so the two always add up to
        /// the stored total whatever heads a line carries.
        /// </summary>
        private static async Task LoadDemandRecoveryAsync(SocietyDashboardVM vm, ISocietyDashboardRepository repo, string brCode, DateTime yearStart)
        {
            var yearEnd = yearStart.AddYears(1);
            var demands = await repo.GetDemandRecoveryAsync(brCode, yearStart, yearEnd);
            var offices = (await repo.GetDemandOfficeStatusAsync(brCode, yearStart, yearEnd))
                .ToDictionary(o => o.DemandId);

            vm.DemandRecovery = demands
                .OrderBy(d => d.DemandDate)
                .Select(d =>
                {
                    offices.TryGetValue(d.DemandId, out var o);
                    return new DashboardDemandMonth
                    {
                        DemandId = d.DemandId,
                        DemandDate = d.DemandDate,
                        Members = d.Members,
                        CurrentDemand = d.CurrentDemand,
                        ArrearDemand = Math.Max(d.TotalDemand - d.CurrentDemand, 0),
                        TotalDemand = d.TotalDemand,
                        Recovered = d.Recovered,
                        Offices = o?.Offices ?? 0,
                        OfficesAppropriated = o?.Appropriated ?? 0,
                        OfficesSaved = o?.Saved ?? 0
                    };
                })
                .ToList();
        }

        private static async Task LoadDepositsAsync(SocietyDashboardVM vm, ISocietyDashboardRepository repo, string brCode, DateTime asOn)
        {
            var depositNames = (await repo.GetDepositNamesAsync(brCode))
                .GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Name);
            var deposits = (await repo.GetDepositBalancesAsync(brCode, asOn))
                .GroupBy(d => d.Id)
                .Select(g => new DashboardDeposit
                {
                    Kind = "Deposit",
                    Name = depositNames.TryGetValue(g.Key, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : $"Deposit {g.Key}",
                    Accounts = g.Count(d => d.Balance >= Nil),
                    Balance = g.Sum(d => d.Balance)
                });

            var tdNames = (await repo.GetTermDepositSchemeNamesAsync(brCode))
                .GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Name);
            var termDeposits = (await repo.GetTermDepositBalancesAsync(brCode, asOn))
                .GroupBy(d => d.Id)
                .Select(g => new DashboardDeposit
                {
                    Kind = "Term deposit",
                    Name = tdNames.TryGetValue(g.Key, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : $"Scheme {g.Key}",
                    Accounts = g.Count(d => d.Balance >= Nil),
                    Balance = g.Sum(d => d.Balance)
                });

            vm.Deposits = deposits.Concat(termDeposits)
                .Where(d => d.Accounts > 0 || Math.Abs(d.Balance) >= Nil)
                .OrderByDescending(d => d.Balance)
                .ToList();
            vm.DepositBalance = vm.Deposits.Sum(d => d.Balance);
        }

        private async Task LoadAccountsAsync(SocietyDashboardVM vm, ISocietyDashboardRepository repo, string brCode, decimal yrId, DateTime yearStart, DateTime asOn)
        {
            var statement = await _unitOfWork.Accounts.StatementLedgers(brCode, yrId, yearStart, asOn);
            var closing = statement.GroupBy(s => s.LedgerId).ToDictionary(g => g.Key, g => (double)g.Sum(s => s.Closing));

            var ledgers = await repo.GetCashAndBankLedgersAsync(brCode);
            foreach (var ledger in ledgers)
                ledger.Balance = closing.TryGetValue(ledger.LedgerId, out var balance) ? balance : 0;

            vm.CashAndBankLedgers = ledgers.OrderByDescending(l => l.IsCash).ThenByDescending(l => l.Balance).ToList();
            vm.CashAndBank = ledgers.Sum(l => l.Balance);
            vm.Income = (double)statement.Where(s => s.FinalId == IncomeFinalId).Sum(s => s.Closing);
            vm.Expenditure = (double)statement.Where(s => s.FinalId == ExpenditureFinalId).Sum(s => s.Closing);
        }
    }
}
