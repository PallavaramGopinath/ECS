using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public record DepositBook(List<TermDeposit_Master> Accounts, Dictionary<long,TermDeposit_Schemes> Schemes,
    ILookup<decimal,TermDeposit_Trn> Rows, Dictionary<decimal,DepositContractRule> Rules, HashSet<decimal> Ledgers)
{
    public DateOnly? Cutover { get; init; }
    public HashSet<decimal> DailyIds { get; init; } = [];
}

public sealed partial class EcsDepositInterestRepository(CSISContext context) : EcsInterestPostingRepository(context)
{
    public async Task<DepositBook> ReadAsync(string branch, DateTime day, decimal[]? ids = null, bool historical = false)
    {
        var accounts = await db.TermDeposit_Master.AsNoTracking().Where(x => x.BrCode == branch &&
            !x.TD_Delete && x.Voc_Status == "V" && x.ValueDate <= day && (historical || !x.AccountClosed) &&
            (ids == null || ids.Contains(x.TD_Id))).ToListAsync();
        var schemes = await db.TermDeposit_Schemes.AsNoTracking().Where(x => x.BrCode == branch &&
            (historical || !x.TDScheme_Delete)).ToDictionaryAsync(x => x.TDScheme_Id);
        var keys = accounts.Select(a => a.TD_Id).ToArray();
        var rows = await db.TermDeposit_Trn.AsNoTracking().Where(x => x.BrCode == branch && keys.Contains(x.TD_Id)
            && !x.TD_Delete && x.Voc_Status == "V" && x.Trn_Date <= day).ToListAsync();
        var rules = await db.Set<DepositContractRule>().AsNoTracking().Where(x => x.BrCode == branch &&
            keys.Contains(x.TD_Id)).ToDictionaryAsync(x => x.TD_Id);
        var cutover = await CutoverAsync(branch,DateOnly.FromDateTime(day));
        var interestIds = rows.Where(t => t.InterestCalculatedAmount != 0).Select(t => t.TDTrn_Id).ToArray();
        var daily = cutover == null ? new HashSet<decimal>() : await db.EcsInterestEvent.AsNoTracking()
            .Where(e => e.BrCode == branch && e.Ledger_Type == "termdeposit_trn" && e.Ledger_Id != null
                && interestIds.Contains(e.Ledger_Id.Value) && e.Head == "ordinary" && e.Source == "day_end" && e.BusinessDate <= DateOnly.FromDateTime(day))
            .Select(e => e.Ledger_Id!.Value).ToHashSetAsync();
        return new(accounts, schemes, rows.ToLookup(x => x.TD_Id), rules, await LedgersAsync(branch))
            { Cutover=cutover, DailyIds=daily };
    }

    public Task<HashSet<decimal>> LedgersAsync(string branch) =>
        db.Fin_Ledger.Where(x => x.BrCode == branch && !x.Led_Delete && x.Led_Id > 0 &&
            x.Led_Id != BranchScopedId.Floor(branch)).Select(x => x.Led_Id).ToHashSetAsync();

    public Task<List<Staging_Details>> PendingAsync(string branch, decimal exclude) =>
        db.Staging_Details.AsNoTracking().Where(x => x.BrCode == branch && x.Staging_Id != exclude &&
            (x.Staging_Status == "I" || x.Staging_Status == "M") &&
            (x.Related_Account_Id == 7 || x.Related_Account_Id == 8 || x.Related_Account_Id == 9 ||
             x.Related_Account_Id == 27)).ToListAsync();

    public Task<bool> HolderAsync(string branch, decimal id, decimal member) =>
        db.TermDeposit_Members.AnyAsync(x => x.BrCode == branch && x.TD_Id == id &&
            !x.TDMem_Delete && x.Voc_Status == "V" && x.Mem_Id == member);

    /// Active calendar rows, holidays included, from the day through its month-end.
    public Task<List<Business_Day>> CalendarThroughMonthEndAsync(string branch, DateTime day) =>
        db.Business_Day.AsNoTracking().Where(x => x.BrCode == branch && !x.Calendar_Delete &&
            x.Calendar_Date >= day && x.Calendar_Date < day.AddDays(1-day.Day).AddMonths(1)).ToListAsync();

    public Task<string?> SnapshotAsync(string branch, DateTime day) =>
        db.Set<AnnualDepositSchedule>().Where(x => x.BrCode == branch && x.BusinessDate == day)
            .Select(x => x.Payload).SingleOrDefaultAsync();

    public Task<bool> MakerAllowed(string branch, decimal user) =>
        db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM ecs_td_viewer WHERE brcode={branch} AND usr_id={user}").AnyAsync();

    public Task<List<DateTime>> HistoryAsync(string branch) =>
        db.Set<AnnualDepositSchedule>().Where(x => x.BrCode == branch).OrderByDescending(x => x.BusinessDate)
            .Select(x => x.BusinessDate).ToListAsync();

    public void Save(AnnualDepositSchedule schedule) => db.Add(schedule);
    public void MarkNew(string branch, decimal id, int frequency) =>
        db.Add(new DepositContractRule { BrCode = branch, TD_Id = id, Method = frequency == 1 ? "monthly-v2" : "contract" });

    public async Task RecordAsync(string branch, DateTime day, decimal user, decimal year, List<TermDeposit_Trn> rows)
    {
        if (rows.Count == 0) return;
        var floor = BranchScopedId.Floor(branch);
        if (await db.TermDeposit_IntCalc_Calender.AnyAsync(x => x.BrCode == branch && x.TDCalc_Date == day && !x.TDCalc_Delete))
            throw new InvalidOperationException("Deposit interest has already run for this business date.");
        var run = BranchScopedId.Next(branch, await db.TermDeposit_IntCalc_Calender
            .Where(x => x.BrCode == branch).MaxAsync(x => (decimal?)x.TDCalc_Id));
        var last = await db.TermDeposit_Trn.Where(x => x.BrCode == branch && x.TDTrn_Id >= floor &&
            x.TDTrn_Id <= floor + BranchScopedId.MaxRunningNumber).MaxAsync(x => (decimal?)x.TDTrn_Id);
        var ids = rows.Select(x => x.TD_Id).Distinct().ToArray();
        var serial = await db.TermDeposit_Trn.Where(x => x.BrCode == branch && ids.Contains(x.TD_Id))
            .GroupBy(x => x.TD_Id).Select(g => new { Id = g.Key, N = g.Max(x => x.Trn_SlNo) })
            .ToDictionaryAsync(x => x.Id, x => x.N);
        db.Add(new TermDeposit_IntCalc_Calendar { TDCalc_Id = run, TDCalc_Date = day,
            BrCode = branch, Usr_Id = user, Yr_Id = year });
        foreach (var row in rows)
        {
            row.TDTrn_Id = BranchScopedId.Next(branch, last);
            last = row.TDTrn_Id;
            row.TDCalc_Id = run;
            row.Trn_SlNo = serial[row.TD_Id] = serial.GetValueOrDefault(row.TD_Id) + 1;
            row.BrCode = branch;
            row.Voc_Id = floor;
            row.Trn_Date = day;
            row.Usr_Id = user;
            row.Yr_Id = year;
        }
        db.AddRange(rows);
    }

    public Task<List<LaterDepositPayment>> LaterPaymentsAsync(string branch, DateTime after, DateTime through, decimal[] ids) =>
        db.TermDeposit_Trn.Where(t => t.BrCode == branch && !t.TD_Delete && t.Voc_Status == "V" &&
            ids.Contains(t.TD_Id) && t.Trn_Date > after && t.Trn_Date <= through && t.InterestPaidAmount != 0)
            .OrderBy(t => t.Trn_Date).ThenBy(t => t.TDTrn_Id)
            .Select(t => new LaterDepositPayment(t.TD_Id, t.Trn_Date, t.Voc_Id, t.InterestPaidAmount)).ToListAsync();

    public async Task<List<DepositMovement>> MovementsAsync(string branch, DateTime day)
    {
        var rows = await (from t in db.TermDeposit_Trn
            join m in db.TermDeposit_Master on t.TD_Id equals m.TD_Id
            join s in db.TermDeposit_Schemes on m.TDScheme_Id equals s.TDScheme_Id
            where t.BrCode == branch && m.BrCode == branch && s.BrCode == branch &&
                (s.TDSchemeType == "F" || s.TDSchemeType == "C" || s.TDSchemeType == "R") &&
                !t.TD_Delete && t.Voc_Status == "V" && t.Trn_Date == day &&
                (t.InterestCalculatedAmount != 0 || t.InterestPaidAmount != 0 || t.DepositPaidAmount != 0)
            orderby t.TDCalc_Id, t.TD_Id, t.Trn_SlNo
            select new { t.TD_Id, m.TD_No, t.TDCalc_Id, t.Voc_Id, t.InterestAppliedDate,
                t.InterestCalculatedAmount, t.InterestPaidAmount, t.DepositPaidAmount, s.Led_Id, s.IntLed_Id })
            .ToListAsync();
        var floor = BranchScopedId.Floor(branch);
        var vouchers = rows.Where(x => x.Voc_Id > 0 && x.Voc_Id != floor).Select(x => x.Voc_Id).Distinct().ToArray();
        var actual = await db.Fin_Voucher_Trn.AsNoTracking().Where(x => x.BrCode == branch &&
            vouchers.Contains(x.Voc_Id) && !x.FinVocTr_Delete && x.Voc_Status == "V")
            .Select(x => new { x.Voc_Id, x.Led_Id, x.Voc_Rpt, x.Voc_Pmt }).ToListAsync();
        var recovery = await db.Map_General.Where(x => x.BrCode == branch)
            .Select(x => x.FD_Excess_IntPaid_Id).FirstOrDefaultAsync();
        var status = new Dictionary<decimal,string>();
        foreach (var voucher in rows.Where(x => x.Voc_Id > 0 && x.Voc_Id != floor).GroupBy(x => x.Voc_Id))
        {
            // Cash and adjustment splits may share a ledger. Compare each side separately.
            var expected = voucher.SelectMany(x => new[] {
                (Ledger: x.Led_Id, Credit: false, Amount: x.DepositPaidAmount),
                (Ledger: x.InterestPaidAmount < 0 ? recovery : x.IntLed_Id, Credit: x.InterestPaidAmount < 0,
                    Amount: Math.Abs(x.InterestPaidAmount))
            }).Where(x => x.Amount > 0).GroupBy(x => (x.Ledger, x.Credit));
            var differences = new List<string>();
            foreach (var split in expected)
            {
                var posted = actual.Where(x => x.Voc_Id == voucher.Key && x.Led_Id == split.Key.Ledger)
                    .Sum(x => split.Key.Credit ? x.Voc_Rpt : x.Voc_Pmt);
                var amount = split.Sum(x => x.Amount);
                if (Math.Abs(posted - amount) >= 0.005)
                    differences.Add($"GL {split.Key.Ledger} expected {amount:N2}, posted {posted:N2}");
            }
            status[voucher.Key] = differences.Count > 0 ? string.Join(", ", differences) : "Settlement matches mapped GL";
        }
        return rows.Select(t => new DepositMovement(day,t.TD_Id,t.TD_No,t.TDCalc_Id,t.Voc_Id,t.InterestAppliedDate,
            t.InterestCalculatedAmount,t.InterestPaidAmount,status.GetValueOrDefault(t.Voc_Id))).ToList();
    }
}
