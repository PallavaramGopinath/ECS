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
        .Where(day => day.BrCode == branch && !day.Calendar_Delete && day.Calendar_Status == "N")
        .OrderBy(day => day.Calendar_Id).FirstOrDefaultAsync();

    public Task<mem_master?> GetMemberAsync(decimal memberId, string branch, bool update = false)
    {
        var members = update ? db.mem_master.AsTracking() : db.mem_master.AsNoTracking();
        return members.SingleOrDefaultAsync(m => m.brcode == branch && m.mem_id == memberId && !m.memberdelete);
    }

    public Task<bool> HasPendingAsync(decimal memberId, string branch, decimal excludingStagingId) =>
        (from master in db.Staging_Master
         join detail in db.Staging_Details on master.Staging_Id equals detail.Staging_Id
         where master.BrCode == branch && detail.BrCode == branch && master.Staging_Id != excludingStagingId
              && (master.Member_Id == memberId || detail.Member_Id == memberId)
              && (master.Staging_Status == "I" || master.Staging_Status == "M")
              && (detail.Staging_Status == "I" || detail.Staging_Status == "M")
         select detail.Id).AnyAsync();

    public Task<bool> HasApprovedAsync(decimal memberId, string branch) =>
        (from master in db.Staging_Master
         join detail in db.Staging_Details on master.Staging_Id equals detail.Staging_Id
         where master.BrCode == branch && detail.BrCode == branch && master.Member_Id == memberId
              && master.Staging_Status == "V" && detail.Staging_Status == "V"
              && detail.Related_Account_Id == MemberDepositPaymentVM.AccountId
         select detail.Id).AnyAsync();

    public Task<bool> IsSettlementAsync(decimal stagingId, string branch) =>
        db.Staging_Details.AnyAsync(d => d.BrCode == branch && d.Staging_Id == stagingId
            && d.Related_Account_Id == MemberDepositPaymentVM.AccountId);

    public async Task<(Staging_Master? Master, Staging_Details? Detail)> GetSettlementAsync(decimal stagingId, string branch)
    {
        var master = await db.Staging_Master.SingleOrDefaultAsync(s => s.BrCode == branch && s.Staging_Id == stagingId);
        var lines = await db.Staging_Details.Where(s => s.BrCode == branch && s.Staging_Id == stagingId).ToListAsync();
        return (master, lines.Count == 1 && lines[0].Related_Account_Id == MemberDepositPaymentVM.AccountId ? lines[0] : null);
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
            .Select(r => new Deposit_Roi_Templates { Deposit_Id = r.Deposit_Id, Wef = r.Wef, Interest_Rate = r.Interest_Rate })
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
        var id = await db.Mem_Trn.Where(t => t.BrCode == branch).MaxAsync(t => (decimal?)t.Mem_Trn_Id) ?? 0;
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

    public async Task AddBankReferenceAsync(Fin_Voucher_Bank entry)
    {
        entry.Fvb_Id = (await db.Fin_Voucher_Bank.MaxAsync(b => (decimal?)b.Fvb_Id) ?? 0) + 1;
        db.Fin_Voucher_Bank.Add(entry);
    }

    public async Task AddDepositRowsAsync(List<Deposit_Trn> rows, string branch)
    {
        if (rows.Count == 0) return;
        var id = await db.Deposit_Trn.Where(t => t.BrCode == branch).MaxAsync(t => (decimal?)t.Trn_Id) ?? 0;
        var member = rows[0].Mem_Id;
        var serials = await db.Deposit_Trn.Where(t => t.BrCode == branch && t.Mem_Id == member)
            .GroupBy(t => t.Deposit_Id).Select(g => new { Id = g.Key, Serial = g.Max(t => t.Trn_SlNo) })
            .ToDictionaryAsync(g => g.Id, g => g.Serial);
        foreach (var row in rows)
        {
            id = BranchScopedId.Next(branch, id);
            row.Trn_Id = id;
            row.Trn_SlNo = serials.GetValueOrDefault(row.Deposit_Id) + 1;
            serials[row.Deposit_Id] = row.Trn_SlNo;
        }
        db.Deposit_Trn.AddRange(rows);
    }

    public async Task<(int Receipt, int Payment)> NextVoucherNumbersAsync(string branch, decimal year)
    {
        var vouchers = db.Fin_Voucher.Where(v => v.BrCode == branch && v.Yr_Id == year);
        var receipt = await vouchers.Where(v => v.Voc_Rpt_Mode == "AR" || v.Voc_Rpt_Mode == "QR")
            .MaxAsync(v => (int?)v.Voc_Rpt_SlNo) ?? 0;
        var payment = await vouchers.Where(v => v.Voc_Pmt_Mode == "VR" || v.Voc_Pmt_Mode == "PT"
            || v.Voc_Pmt_Mode == "PC" || v.Voc_Pmt_Mode == "PQ" || v.Voc_Pmt_Mode == "PA")
            .MaxAsync(v => (int?)v.Voc_Pmt_SlNo) ?? 0;
        return (receipt + 1, payment + 1);
    }
}
