using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed class MemberDepositPaymentRepository(CSISContext db) : IMemberDepositPaymentRepository
{
    public Task LockAsync(string branch) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({"DP:" + branch}, 0))");

    public Task<Business_Day?> GetBusinessDayAsync(string branch) => db.Business_Day.AsNoTracking()
        .Where(day => day.BrCode == branch && !day.Calendar_Delete && day.Calendar_Status == ((char)Status.DayBegin).ToString())
        .SingleOrDefaultAsync();

    public Task<mem_master?> GetMemberAsync(decimal memberId, string branch, bool update = false)
    {
        var members = update ? db.mem_master.AsTracking() : db.mem_master.AsNoTracking();
        return members.SingleOrDefaultAsync(m => m.brcode == branch && m.mem_id == memberId && !m.memberdelete);
    }

    public Task<bool> HasPendingAsync(decimal memberId, string branch, decimal excludingStagingId) =>
        PendingDetails(memberId, branch).AnyAsync(d => d.Staging_Id != excludingStagingId);

    public Task<bool> HasPendingCancellationAsync(decimal memberId, string branch) =>
        PendingDetails(memberId, branch).AnyAsync(d => d.Related_Account_Id == MemberDepositPaymentVM.AccountId);

    private IQueryable<Staging_Details> PendingDetails(decimal memberId, string branch) =>
         from master in db.Staging_Master
         join detail in db.Staging_Details on master.Staging_Id equals detail.Staging_Id
         where master.BrCode == branch && detail.BrCode == branch
              && (master.Member_Id == memberId || detail.Member_Id == memberId)
              && (master.Staging_Status == "I" || master.Staging_Status == "M")
              && (detail.Staging_Status == "I" || detail.Staging_Status == "M")
         select detail;

    public Task<bool> HasApprovedAsync(decimal memberId, string branch) =>
        ApprovedCancellations(db, branch).AnyAsync(settlement => settlement.MemberId == memberId);

    internal static IQueryable<ApprovedMemberCancellation> ApprovedCancellations(CSISContext db, string branch)
    {
        var current = from master in db.Staging_Master
                      join detail in db.Staging_Details on master.Staging_Id equals detail.Staging_Id
                      where master.BrCode == branch && detail.BrCode == branch && master.Staging_Status == "V"
                          && detail.Staging_Status == "V" && detail.Related_Account_Id == MemberDepositPaymentVM.AccountId
                      select new { master.Member_Id, master.Staging_Id, master.Created_Date, master.Voc_Id };
        var archived = from entry in db.Staging_History
                       where entry.BrCode == branch && entry.Staging_Status == "V"
                           && entry.Related_Account_Id == MemberDepositPaymentVM.AccountId
                       select new { entry.Member_Id, entry.Staging_Id, entry.Created_Date, entry.Voc_Id };
        return current.Union(archived).Select(row => new ApprovedMemberCancellation
        {
            MemberId = row.Member_Id, StagingId = row.Staging_Id, Date = row.Created_Date, VoucherId = row.Voc_Id
        });
    }

    public Task<MemberDepositPaymentArchive?> GetArchivedSettlementAsync(decimal stagingId, string branch) =>
        db.Staging_History.AsNoTracking().Where(entry => entry.BrCode == branch && entry.Staging_Id == stagingId
            && entry.Related_Account_Id == MemberDepositPaymentVM.AccountId && entry.Staging_Status == "V")
            .OrderByDescending(entry => entry.Created_Date).ThenByDescending(entry => entry.Id)
            .Select(entry => new MemberDepositPaymentArchive(entry.Related_Account_Data, entry.Voc_Id)).FirstOrDefaultAsync();

    public Task<List<MemberDepositPaymentHistoryItem>> GetHistoryAsync(string branch, DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return (from settlement in ApprovedCancellations(db, branch)
                join member in db.mem_master.Where(m => m.brcode == branch) on settlement.MemberId equals member.mem_id
                where settlement.Date >= start && settlement.Date < end
                orderby member.memberno, settlement.StagingId
                select new MemberDepositPaymentHistoryItem(settlement.StagingId,
                    member.memberno + " " + member.membername, settlement.VoucherId)).ToListAsync();
    }

    internal sealed class ApprovedMemberCancellation
    {
        public decimal MemberId { get; init; }
        public decimal StagingId { get; init; }
        public DateTime Date { get; init; }
        public decimal? VoucherId { get; init; }
    }

    public Task<bool> IsSettlementAsync(decimal stagingId, string branch) =>
        db.Staging_Details.AnyAsync(d => d.BrCode == branch && d.Staging_Id == stagingId
            && d.Related_Account_Id == MemberDepositPaymentVM.AccountId);

    public async Task<(Staging_Master? Master, Staging_Details? Detail, List<Staging_Details> Adjustments)> GetSettlementAsync(decimal stagingId, string branch)
    {
        var master = await db.Staging_Master.SingleOrDefaultAsync(s => s.BrCode == branch && s.Staging_Id == stagingId);
        var lines = await db.Staging_Details.Where(s => s.BrCode == branch && s.Staging_Id == stagingId).ToListAsync();
        var cancellation = lines.Where(l => l.Related_Account_Id == MemberDepositPaymentVM.AccountId).ToList();
        return (master, cancellation.Count == 1 ? cancellation[0] : null,
            lines.Where(l => l.Related_Account_Id != MemberDepositPaymentVM.AccountId).OrderBy(l => l.Id).ToList());
    }

    public Task<List<Loan_Master>> GetLoanAccountsAsync(decimal memberId, string branch, DateTime date) =>
        db.Loan_Master.Where(l => l.BrCode == branch && l.Mem_Id == memberId && l.San_Date < date.Date.AddDays(1)
            && !l.Loan_Delete && !l.IsAccountClosed && l.Voc_Status == "V").OrderBy(l => l.Loan_Id).ToListAsync();

    public Task<List<SBCA_Master>> GetSavingsAccountsAsync(decimal memberId, string branch) =>
        db.SBCA_Master.Where(a => a.BrCode == branch && a.Mem_Id == memberId
            && !a.Acc_Delete && a.Voc_Status == "V").OrderBy(a => a.Acc_Id).ToListAsync();

    public async Task<MemberSettlementData> LoadAsync(decimal memberId, string branch, DateTime date)
    {
        var end = date.Date.AddDays(1);
        var ledgerRows = await db.Mem_Trn.AsNoTracking().Where(t => t.BrCode == branch && t.Mem_Id == memberId
            && !t.MemTrn_Delete && t.Voc_Status == "V" && t.Trn_Date < end).OrderBy(t => t.Mem_Trn_Id).ToListAsync();
        var payableIds = ledgerRows.Where(t => t.PbleMaster_Id > 0 && t.Trn_Type == 3)
            .Select(t => t.PbleMaster_Id).Distinct().ToList();
        var dividend = await db.Mem_Payable_Master.AsNoTracking().Where(p => p.BrCode == branch
            && payableIds.Contains(p.PbleMaster_Id) && p.PbleType == 1 && p.Master_Status == "T"
            && !p.Master_Delete && p.ToDate < end && (p.Transfered_Date ?? p.Calculate_Date ?? p.ToDate) < end)
            .OrderBy(p => p.FromDate).ThenBy(p => p.PbleMaster_Id).ToListAsync();
        var depositRows = await db.Deposit_Trn.AsNoTracking().Where(t => t.BrCode == branch && t.Mem_Id == memberId
            && t.Is_Active && t.Trn_Date < end).OrderBy(t => t.Trn_Date).ThenBy(t => t.Trn_SlNo).ThenBy(t => t.Trn_Id).ToListAsync();
        var depositTypes = await db.Deposit_Masters.AsNoTracking().Where(d => d.BrCode == branch).ToListAsync();
        var rates = await db.Deposit_Roi_Templates.AsNoTracking().Where(r => r.BrCode == branch && r.is_Active && r.Wef != null)
            .OrderBy(r => r.Wef).ThenBy(r => r.Roi_Id)
            .Select(r => new Deposit_Roi_Templates { Deposit_Id = r.Deposit_Id, Wef = r.Wef, Interest_Rate = r.Interest_Rate, is_Active = r.is_Active })
            .ToListAsync();
        var savingsSchemes = await db.SBCA_Schemes.AsNoTracking().Where(s => s.BrCode == branch && !s.SBCA_Delete).ToListAsync();
        var savingsRates = await db.Mem_Payable_Master.AsNoTracking().Where(p => p.BrCode == branch
            && p.PbleType == 7 && !p.Master_Delete && p.ToDate < end)
            .OrderBy(p => p.ToDate).ThenBy(p => p.PbleMaster_Id).ToListAsync();
        var suspense = await db.Map_SuspenseAccounts.AsNoTracking().Where(s => s.BrCode == branch).ToListAsync();
        var ledgers = await db.Fin_Ledger.AsNoTracking().Where(l => l.BrCode == branch && !l.Led_Delete)
            .Select(l => l.Led_Id).ToListAsync();
        var banks = await db.Map_Banks.AsNoTracking().Where(b => b.BrCode == branch && ledgers.Contains(b.Led_Id))
            .OrderBy(b => b.Led_Name).ThenBy(b => b.Led_Id)
            .Select(b => new MemberSettlementBank(b.Led_Id, b.Led_Name ?? "")).ToListAsync();
        var guarantees = await (from guarantor in db.Loan_Members
                                join loan in db.Loan_Master on guarantor.Loan_Id equals loan.Loan_Id
                                where guarantor.BrCode == branch && loan.BrCode == branch && guarantor.Mem_Id == memberId
                                     && loan.Mem_Id != memberId && guarantor.Mem_Guarantor > 0 && !guarantor.Mem_Delete
                                     && !loan.IsAccountClosed && !loan.Loan_Delete && loan.Voc_Status == "V"
                                     && guarantor.Voc_Status == "V"
                                select loan.Loan_No ?? loan.Loan_Id.ToString()).Distinct().OrderBy(x => x).ToListAsync();
        var securities = await (from loan in db.Loan_Master
                                join lien in db.Lien on loan.Loan_Id equals lien.Loan_Id
                                where loan.BrCode == branch && lien.BrCode == branch && loan.Mem_Id == memberId
                                     && !lien.Lien_Closed && !lien.Lien_Delete && lien.Voc_Status == "V"
                                select loan.Loan_Id).Distinct().ToListAsync();
        return new(ledgerRows, dividend, depositRows, depositTypes, rates, savingsSchemes, savingsRates, suspense,
            banks, ledgers.ToHashSet(), guarantees, securities.ToHashSet());
    }

    public async Task<MemberSettlementTermData> GetTermDepositsAsync(decimal memberId, string branch, DateTime date)
    {
        var holders = db.TermDeposit_Members.AsNoTracking().Where(h => h.BrCode == branch && !h.TDMem_Delete && h.Voc_Status == "V");
        var accounts = await db.TermDeposit_Master.AsNoTracking().Where(a => a.BrCode == branch
            && !a.AccountClosed && !a.TD_Delete && a.Voc_Status == "V"
            && (a.Mem_Id == memberId || holders.Any(h => h.TD_Id == a.TD_Id && h.Mem_Id == memberId)))
            .OrderBy(a => a.TD_Id).Select(a => new MemberSettlementTermAccount(a,
                holders.Where(h => h.TD_Id == a.TD_Id).Select(h => h.Mem_Id).Distinct().Count(),
                holders.Any(h => h.TD_Id == a.TD_Id && h.Mem_Id == memberId))).ToListAsync();
        var ids = accounts.Select(a => a.Account.TD_Id).ToList();
        var schemeIds = accounts.Select(a => a.Account.TDScheme_Id).Distinct().ToList();
        var schemes = await db.TermDeposit_Schemes.AsNoTracking().Where(s => s.BrCode == branch && !s.TDScheme_Delete
            && schemeIds.Contains(s.TDScheme_Id)).ToListAsync();
        var rows = await db.TermDeposit_Trn.AsNoTracking().Where(t => t.BrCode == branch && ids.Contains(t.TD_Id)
            && !t.TD_Delete && t.Voc_Status == "V").OrderBy(t => t.TDTrn_Id).ToListAsync();
        var rates = await db.TermDeposit_Roi_Template.AsNoTracking().Where(r => r.BrCode == branch && !r.TDRoi_Delete
            && schemeIds.Contains(r.TDScheme_Id) && r.Wef < date.Date.AddDays(1))
            .OrderBy(r => r.Wef).ThenBy(r => r.Roi_Id).ToListAsync();
        var foreclosure = await db.TermDeposit_FcTemplate.AsNoTracking().Where(f => f.BrCode == branch && !f.TDfc_Delete
            && f.TD_Type == 3 && f.TDfc_Wef != null && f.TDfc_Wef < date.Date.AddDays(1))
            .OrderBy(f => f.TDfc_Wef).ThenBy(f => f.TDfc_Id).ToListAsync();
        var liens = await db.Lien.AsNoTracking().Where(l => l.BrCode == branch && ids.Contains(l.TD_Id)
            && !l.Lien_Closed && !l.Lien_Delete && l.Voc_Status == "V").Select(l => l.TD_Id).ToListAsync();
        return new(accounts, schemes, rows.Where(t => t.Trn_Date.Date <= date.Date).ToList(), rates, foreclosure,
            rows.Where(t => t.Trn_Date.Date > date.Date).Select(t => t.TD_Id).ToHashSet(), liens.ToHashSet());
    }

    public void RemoveDetail(Staging_Details detail) => db.Staging_Details.Remove(detail);

    public async Task<bool> AreLedgersActiveAsync(string branch, decimal[] ids) =>
        await db.Fin_Ledger.CountAsync(l => l.BrCode == branch && !l.Led_Delete && ids.Contains(l.Led_Id)) == ids.Length;

    public async Task<AdjustmentAccount?> GetAdjustmentAccountAsync(string branch, Staging_Details row)
    {
        // Product entries can include both a payout and charges. Check the primary side against the same
        // active member catalogue as Select Account, and never append a second cancellation.
        var side = row.Payment_Amount > 0 ? "P" : "R";
        var account = await TransactionsRepository.TransactionAccounts(db, side, "M")
            .Where(a => a.Acc_Id == row.Related_Account_Id && a.Acc_Id != MemberDepositPaymentVM.AccountId)
            .Select(a => new { a.Acc_Id, a.Acc_Name, a.Acc_Status, a.Component_Name })
            .SingleOrDefaultAsync();
        if (account == null) return null;
        if (!string.IsNullOrWhiteSpace(account.Component_Name))
            return row.Ledger_Id == 0 ? new AdjustmentAccount(account.Acc_Name, account.Acc_Status) : null;

        var ledger = await db.Fin_Ledger.Where(l => l.BrCode == branch && !l.Led_Delete && l.Led_Id == row.Ledger_Id
                && !db.Map_General.Any(m => m.BrCode == branch && m.Cash_Led_Id == l.Led_Id))
            .Select(l => new
            {
                l.Led_Name,
                Bank = db.Map_Banks.Any(b => b.BrCode == branch && b.Led_Id == l.Led_Id),
                Share = db.Map_General.Any(m => m.BrCode == branch && m.ShareCapital_Led_Id == l.Led_Id),
                Suspense = db.Map_SuspenseAccounts.Where(s => s.BrCode == branch && s.Led_Id == l.Led_Id)
                    .Select(s => s.Sus_Type).FirstOrDefault()
            }).SingleOrDefaultAsync();
        if (ledger?.Led_Name == null || ledger.Bank != (account.Acc_Id == 11)) return null;
        if ((account.Acc_Id == 3 && ledger.Suspense != 2) || (account.Acc_Id == 4 && ledger.Suspense != 1)
            || (account.Acc_Id == 5 && !ledger.Share)) return null;

        // Keep a mapped member ledger in sync even when selected through Ledger Entry.
        return ledger.Suspense switch
        {
            2 => new(ledger.Led_Name, "GB", 2),
            1 => new(ledger.Led_Name, "GT", 1),
            _ when ledger.Share => new(ledger.Led_Name, "GS", 3),
            _ => new(ledger.Led_Name, account.Acc_Status)
        };
    }

    public async Task AddDetailsAsync(Staging_Details detail)
    {
        var last = await db.Staging_Details.Where(d => d.BrCode == detail.BrCode).MaxAsync(d => (decimal?)d.Id) ?? 0;
        detail.Id = BranchScopedId.Next(detail.BrCode!, last);
        db.Staging_Details.Add(detail);
    }

    public async Task AddMemberRowsAsync(List<Mem_Trn> rows, string branch)
    {
        if (rows.Count == 0) return;
        var memberIds = rows.Select(r => r.Mem_Id).Distinct().ToList();
        var floor = BranchScopedId.Floor(branch);
        var limit = floor + BranchScopedId.MaxRunningNumber;
        var id = await db.Mem_Trn.Where(t => t.Mem_Trn_Id >= floor && t.Mem_Trn_Id <= limit)
            .MaxAsync(t => (decimal?)t.Mem_Trn_Id) ?? floor;
        var serials = await db.Mem_Trn.Where(t => t.BrCode == branch && memberIds.Contains(t.Mem_Id))
            .GroupBy(t => new { t.Mem_Id, t.Trn_Type, t.Led_Id })
            .Select(g => new { g.Key.Mem_Id, g.Key.Trn_Type, g.Key.Led_Id, Serial = g.Max(t => t.Trn_SlNo) })
            .ToDictionaryAsync(t => (t.Mem_Id, t.Trn_Type, t.Led_Id), t => t.Serial);
        foreach (var row in rows)
        {
            id = BranchScopedId.Next(branch, id);
            row.Mem_Trn_Id = id;
            var key = (row.Mem_Id, row.Trn_Type, row.Led_Id);
            row.Trn_SlNo = serials.GetValueOrDefault(key) + 1;
            serials[key] = row.Trn_SlNo;
        }
        db.Mem_Trn.AddRange(rows);
    }

}
