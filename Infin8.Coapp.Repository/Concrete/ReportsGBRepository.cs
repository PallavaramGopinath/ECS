using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public class ReportsGBRepository(CSISContext context) : Repository<Reports_Master>(context), IReportsGBRepository
{
    public Task<List<rptDividendTDFWDWorking>> GetDividendWorkingSheet(decimal pbleMasterId, string brCode) =>
        (from p in context.Mem_Payable
         join m in context.mem_master on p.Mem_Id equals m.mem_id
         where p.PbleMaster_Id == pbleMasterId && !p.Pble_Delete && p.BrCode == brCode && m.brcode == brCode
         orderby m.memberno, p.Trn_Date, p.Pble_SlNo, p.Pble_Id
         select new rptDividendTDFWDWorking
         {
             PbleMaster_Id = p.PbleMaster_Id, Mem_Id = p.Mem_Id, MemberNo = m.memberno, MemberName = m.membername,
             PerNo = m.perno, TokenNo = m.token_personno, Trn_Date = p.Trn_Date,
             Receipt_Amount = p.Receipt_Amount, Payment_Amount = p.Payment_Amount, Closing_Balance = p.Closing_Balance,
             NoOfDays = p.NoOfDays, Interest_Amount = p.Interest_Amount
         }).ToListAsync();

    public Task<List<rptDividendIntOnTDPendingList>> GetDividendPendingList(DateTime asOnDate, string brCode, bool byDividendYear = false)
    {
        var end = byDividendYear ? asOnDate.Date.AddDays(1) : asOnDate;
        // The GB pending lists recognise the calculation for a completed dividend year,
        // even when the society posted it later. Payments always use their posting date.
        return (from t in context.Mem_Trn
                join m in context.mem_master on t.Mem_Id equals m.mem_id
                join p in context.Mem_Payable_Master on t.PbleMaster_Id equals p.PbleMaster_Id
                where t.BrCode == brCode && m.brcode == brCode && p.BrCode == brCode && t.Trn_Type == 3
                    && !t.MemTrn_Delete
                    && (byDividendYear
                        ? p.ToDate < end && p.PbleType == 1 && !p.Master_Delete && t.Voc_Status == "V"
                        : t.Trn_Date <= asOnDate)
                group t by new { m.mem_id, m.memberno, m.membername, m.perno, m.tickettokengangno,
                    p.PbleMaster_Id, p.FromDate, p.ToDate } into g
                where g.Sum(t => t.IntCalc_Amt) - g.Sum(t => !byDividendYear || t.Trn_Date < end ? t.IntPaid_Amt : 0) > 0
                orderby g.Key.FromDate, g.Key.ToDate, g.Key.memberno
                select new rptDividendIntOnTDPendingList
                {
                    Mem_Id = g.Key.mem_id, MemberNo = g.Key.memberno, MemberName = g.Key.membername,
                    PerNo = g.Key.perno, TicketTokenGangNo = g.Key.tickettokengangno, PbleMaster_Id = g.Key.PbleMaster_Id,
                    PendingYear = g.Key.FromDate.ToString("dd-MM-yyyy") + " to " + g.Key.ToDate.ToString("dd-MM-yyyy"),
                    PendingAmt = g.Sum(t => t.IntCalc_Amt) - g.Sum(t => !byDividendYear || t.Trn_Date < end ? t.IntPaid_Amt : 0)
                }).ToListAsync();
    }

    public Task<List<rptDividendPaid>> GetDividendPaidList(DateTime fromDate, DateTime toDate, string brCode)
    {
        var end = toDate.Date.AddDays(1);
        return (from t in context.Mem_Trn
                join m in context.mem_master on t.Mem_Id equals m.mem_id
                join p in context.Mem_Payable_Master on t.PbleMaster_Id equals p.PbleMaster_Id
                where t.BrCode == brCode && m.brcode == brCode && p.BrCode == brCode && t.Trn_Type == 3
                    && !t.MemTrn_Delete && t.Voc_Status == "V" && !m.memberdelete && !p.Master_Delete && p.PbleType == 1
                    && t.Trn_Date >= fromDate.Date && t.Trn_Date < end
                group t by new { m.mem_id, m.memberno, m.membername, p.PbleMaster_Id, p.FromDate, p.ToDate } into g
                where g.Sum(t => t.IntPaid_Amt) > 0
                orderby g.Key.memberno, g.Key.FromDate, g.Key.PbleMaster_Id
                select new rptDividendPaid
                {
                    Mem_Id = g.Key.mem_id, MemberNo = g.Key.memberno, MemberName = g.Key.membername,
                    PbleMaster_Id = g.Key.PbleMaster_Id, FromDate = g.Key.FromDate, ToDate = g.Key.ToDate, DividendPaid = g.Sum(t => t.IntPaid_Amt)
                }).ToListAsync();
    }
}
