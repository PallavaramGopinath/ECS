using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public partial class AccountsRepository
{
    // Use an exclusive upper bound so vouchers with a time on the last day are included.
    private IQueryable<Fin_Voucher> ExplorerHeaders(string branch, decimal year, DateTime start, DateTime through)
    {
        var end = through.Date.AddDays(1);
        return CSISContext.Fin_Voucher.Where(v => v.BrCode == branch && v.Yr_Id == year &&
            !v.Voc_Delete && v.Voc_Status == "V" && v.Voc_Date >= start.Date && v.Voc_Date < end);
    }

    private IQueryable<Fin_Voucher_Trn> ExplorerLines(string branch, decimal year) =>
        CSISContext.Fin_Voucher_Trn.Where(t => t.BrCode == branch && t.Yr_Id == year &&
            !t.FinVocTr_Delete && t.Voc_Status == "V");

    private IQueryable<AccountPosting> ExplorerPostings(string branch, decimal year, DateTime start, DateTime through) =>
        from v in ExplorerHeaders(branch, year, start, through)
        join t in ExplorerLines(branch, year) on v.Voc_Id equals t.Voc_Id
        select new AccountPosting
        {
            LedgerId = t.Led_Id, VoucherId = v.Voc_Id, Date = v.Voc_Date.Date,
            Number = v.Voc_No, ReceiptNumber = v.Voc_Rpt_No, PaymentNumber = v.Voc_Pmt_No,
            Narration = v.Voc_Narration, Receipts = (decimal)t.Voc_Rpt, Payments = (decimal)t.Voc_Pmt
        };

    private sealed class AccountPosting : AccountVoucherMovement
    {
        public decimal LedgerId { get; set; }
        public DateTime Date { get; set; }
    }

    public async Task<List<AccountLedgerBalance>> ExplorerLedgers(string branch, decimal year, DateTime start, DateTime through)
        => (await StatementLedgers(branch, year, start, through)).Cast<AccountLedgerBalance>().ToList();

    public async Task<List<StatementLedgerBalance>> StatementLedgers(string branch, decimal year, DateTime start, DateTime through, bool profitAndLossOnly = false)
    {
        var cash = CSISContext.Map_General.Where(m => m.BrCode == branch).Select(m => m.Cash_Led_Id);
        var openings = from t in CSISContext.Fin_Ledger_Trn
                       where t.BrCode == branch && t.Yr_Id == year && !t.LedgerTrn_Delete
                       group t by t.Led_Id into g
                       select new { Id = (decimal?)g.Key, Amount = g.Sum(t => (decimal)t.OB_Amt) };
        var movements = from t in ExplorerPostings(branch, year, start, through)
                        group t by t.LedgerId into g
                        select new { Id = (decimal?)g.Key, Receipts = g.Sum(t => t.Receipts), Payments = g.Sum(t => t.Payments) };

        return await (from l in CSISContext.Fin_Ledger
                      join g in CSISContext.Fin_Ledger_Grp on l.Grp_Id equals g.Grp_Id
                      join final in CSISContext.Fin_Ledger_Fnl on g.Fnl_Id equals final.Fnl_Id into finals
                      from final in finals.DefaultIfEmpty()
                      join ob in openings on l.Led_Id equals ob.Id into obs
                      from ob in obs.DefaultIfEmpty()
                      join m in movements on l.Led_Id equals m.Id into totals
                      from m in totals.DefaultIfEmpty()
                      where l.BrCode == branch && g.BrCode == branch && !l.Led_Delete && !g.Grp_Delete
                         && (profitAndLossOnly ? g.Fnl_Id == 3 || g.Fnl_Id == 4 : ob.Id != null || m.Id != null)
                      orderby g.Grp_SlNo, g.Grp_Name, l.Led_Name, l.Led_Id
                      select new StatementLedgerBalance
                      {
                          FinalId = g.Fnl_Id, FinalName = final.Fnl_Name, GroupOrder = g.Grp_SlNo, LedgerOrder = l.Led_SlNo, LedgerCode = l.Led_No,
                          GroupId = g.Grp_Id, GroupName = g.Grp_Name ?? "", LedgerId = l.Led_Id,
                          LedgerName = l.Led_Name ?? "", Opening = (decimal?)ob.Amount ?? 0,
                          Receipts = (decimal?)m.Receipts ?? 0, Payments = (decimal?)m.Payments ?? 0,
                          ReceiptsIncreaseBalance = g.Fnl_Id == 2 || g.Fnl_Id == 3 || cash.Contains(l.Led_Id)
                      }).ToListAsync();
    }

    public Task<List<AccountDayMovement>> ExplorerDays(string branch, decimal year, DateTime start, DateTime through, decimal ledgerId) =>
        (from t in ExplorerPostings(branch, year, start, through)
         where t.LedgerId == ledgerId
         group t by t.Date into g
         orderby g.Key
         select new AccountDayMovement { Date = g.Key, Receipts = g.Sum(t => t.Receipts), Payments = g.Sum(t => t.Payments) }).ToListAsync();

    public Task<List<AccountVoucherMovement>> ExplorerVouchers(string branch, decimal year, DateTime start, DateTime through, decimal ledgerId) =>
        (from t in ExplorerPostings(branch, year, start, through)
         where t.LedgerId == ledgerId
         group t by new { t.VoucherId, t.Number, t.ReceiptNumber, t.PaymentNumber, t.Narration } into g
         orderby g.Key.VoucherId
         select new AccountVoucherMovement
         {
             VoucherId = g.Key.VoucherId, Number = g.Key.Number, ReceiptNumber = g.Key.ReceiptNumber,
             PaymentNumber = g.Key.PaymentNumber, Narration = g.Key.Narration,
             Receipts = g.Sum(t => t.Receipts), Payments = g.Sum(t => t.Payments)
         }).ToListAsync();

    public Task<PostedVoucherPrintVM?> ExplorerVoucher(string branch, decimal year, DateTime start, DateTime through, decimal voucherId, bool forPrint = false)
    {
        var lines = ExplorerLines(branch, year);
        if (forPrint)
        {
            // Cash postings also carry the same money on the control ledger. Older rows have no status marker.
            var cashLedgers = CSISContext.Map_General.Where(m => m.BrCode == branch).Select(m => m.Cash_Led_Id);
            lines = lines.Where(t => t.Voc_Trn_Type != 1 || !cashLedgers.Contains(t.Led_Id));
        }
        return PostedVoucherQuery.ReadAsync(CSISContext, ExplorerHeaders(branch, year, start, through), lines, voucherId, branch);
    }
}
