using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// Read-only aggregates for the society dashboard. Never writes. "On or before asOn" is written as
    /// <c>&lt; asOn.Date + 1 day</c> so rows carrying a time on the business day are included.
    /// </summary>
    public class SocietyDashboardRepository : Repository<Loan_Master>, ISocietyDashboardRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;

        public SocietyDashboardRepository(DbContext context) : base(context)
        {
        }

        private const byte DueByTrnType = 1;
        private const byte DueToTrnType = 2;
        private const byte ShareCapitalTrnType = 3;

        private static DateTime End(DateTime asOn) => asOn.Date.AddDays(1);

        public async Task<List<DashboardMemberRow>> GetMemberCountsAsync(string brCode)
        {
            return await (from m in CSISContext.mem_master
                          where m.brcode == brCode && !m.memberdelete
                          group m by new { m.membertype, m.memberstatus, m.ismemexpired } into g
                          select new DashboardMemberRow
                          {
                              MemberType = g.Key.membertype,
                              MemberStatus = g.Key.memberstatus,
                              IsExpired = g.Key.ismemexpired,
                              Members = g.Count()
                          }).ToListAsync();
        }

        public async Task<List<DashboardAmountRow>> GetShareCapitalByTypeAsync(string brCode, DateTime asOn)
        {
            var end = End(asOn);
            return await (from t in CSISContext.Mem_Trn
                          join m in CSISContext.mem_master on t.Mem_Id equals m.mem_id
                          where t.BrCode == brCode && m.brcode == brCode
                                && t.Trn_Type == ShareCapitalTrnType
                                && !t.MemTrn_Delete && t.Voc_Status == "V"
                                && t.Trn_Date < end
                                && !m.memberdelete
                          group t by m.membertype into g
                          select new DashboardAmountRow
                          {
                              Key = g.Key,
                              Amount = g.Sum(x => x.Rpt_Amt) - g.Sum(x => x.Pmt_Amt)
                          }).ToListAsync();
        }

        public async Task<List<DashboardMemberLedgerRow>> GetMemberLedgerRowsAsync(string brCode, DateTime asOn)
        {
            var end = End(asOn);
            return await (from t in CSISContext.Mem_Trn
                          join l in CSISContext.Fin_Ledger on t.Led_Id equals l.Led_Id
                          where t.BrCode == brCode && l.BrCode == brCode
                                && (t.Trn_Type == DueByTrnType || t.Trn_Type == DueToTrnType)
                                && !t.MemTrn_Delete && t.Voc_Status == "V"
                                && t.Trn_Date < end
                          group t by new { t.Trn_Type, t.Led_Id, l.Led_Name, t.Mem_Id } into g
                          select new DashboardMemberLedgerRow
                          {
                              TrnType = g.Key.Trn_Type,
                              LedgerId = g.Key.Led_Id,
                              LedgerName = g.Key.Led_Name ?? "",
                              MemberId = g.Key.Mem_Id,
                              Receipts = g.Sum(x => x.Rpt_Amt),
                              Payments = g.Sum(x => x.Pmt_Amt)
                          }).ToListAsync();
        }

        public async Task<List<DashboardLoanRow>> GetLoanBalancesAsync(string brCode, DateTime asOn)
        {
            var end = End(asOn);
            return await (from lm in CSISContext.Loan_Master
                          join t in CSISContext.Loan_Trn on lm.Loan_Id equals t.Loan_Id
                          where lm.BrCode == brCode && t.BrCode == brCode
                                && !lm.Loan_Delete && lm.Voc_Status == "V"
                                && !t.TrnTr_Delete && t.Voc_Status == "V"
                                && t.Trn_Date < end
                          group t by new { lm.Loan_Id, lm.Scheme_Id } into g
                          select new DashboardLoanRow
                          {
                              SchemeId = g.Key.Scheme_Id,
                              Disbursed = g.Sum(x => x.Disb_Amt),
                              Outstanding = g.Sum(x => x.Disb_Amt) - g.Sum(x => x.PrlColl_Amt)
                          }).ToListAsync();
        }

        public async Task<List<DashboardFlowRow>> GetLoanFlowAsync(string brCode, DateTime from, DateTime asOn)
        {
            var start = from.Date;
            var end = End(asOn);
            return await (from lm in CSISContext.Loan_Master
                          join t in CSISContext.Loan_Trn on lm.Loan_Id equals t.Loan_Id
                          where lm.BrCode == brCode && t.BrCode == brCode
                                && !lm.Loan_Delete && lm.Voc_Status == "V"
                                && !t.TrnTr_Delete && t.Voc_Status == "V"
                                && t.Trn_Date >= start && t.Trn_Date < end
                          group t by new { lm.Scheme_Id, t.Trn_Date.Year, t.Trn_Date.Month } into g
                          select new DashboardFlowRow
                          {
                              SchemeId = g.Key.Scheme_Id,
                              Year = g.Key.Year,
                              Month = g.Key.Month,
                              Disbursed = g.Sum(x => x.Disb_Amt),
                              Principal = g.Sum(x => x.PrlColl_Amt),
                              Interest = g.Sum(x => x.IntColl_Amt),
                              Iod = g.Sum(x => x.IODColl_Amt),
                              Penal = g.Sum(x => x.PIColl_Amt)
                          }).ToListAsync();
        }

        public async Task<List<DashboardNameRow>> GetLoanSchemeNamesAsync(string brCode)
        {
            return await (from s in CSISContext.Loan_Schemes
                          where s.BrCode == brCode
                          select new DashboardNameRow { Id = s.Scheme_Id, Name = s.Scheme_Name ?? "" }).ToListAsync();
        }

        public async Task<List<DashboardDemandRow>> GetDemandRecoveryAsync(string brCode, DateTime dueFrom, DateTime dueTo)
        {
            return await (from dm in CSISContext.Mem_Demand_Master
                          join d in CSISContext.Mem_Demand on dm.Demand_Id equals d.Demand_Id
                          where dm.BrCode == brCode && d.BrCode == brCode
                                && !dm.DemandMaster_Delete && dm.IsDemandUpdated
                                && dm.DemandDate >= dueFrom && dm.DemandDate < dueTo
                                && d.Is_Active && !d.Stop_Demand
                          group d by new { dm.Demand_Id, dm.DemandDate } into g
                          select new DashboardDemandRow
                          {
                              DemandId = g.Key.Demand_Id,
                              DemandDate = g.Key.DemandDate ?? DateTime.MinValue,
                              Members = g.Select(x => x.Mem_Id).Distinct().Count(),
                              CurrentDemand = g.Sum(x => x.Loan_Prl_Current + x.Loan_Int_Current + x.Loan_PI_Current
                                                         + x.Deposit_Current + x.Deposit_PI_Current + x.Debtor_Current
                                                         + x.RD_Demand + x.DueBy_Current),
                              TotalDemand = g.Sum(x => x.Total_Demand),
                              Recovered = g.Sum(x => x.Total_Collection)
                          }).ToListAsync();
        }

        public async Task<List<DashboardDemandOfficeRow>> GetDemandOfficeStatusAsync(string brCode, DateTime dueFrom, DateTime dueTo)
        {
            return await (from s in CSISContext.Mem_Demand_Status
                          join dm in CSISContext.Mem_Demand_Master on s.Demand_Id equals dm.Demand_Id
                          where s.BrCode == brCode && dm.BrCode == brCode
                                && s.is_Active && !dm.DemandMaster_Delete && dm.IsDemandUpdated
                                && dm.DemandDate >= dueFrom && dm.DemandDate < dueTo
                          group s by s.Demand_Id into g
                          select new DashboardDemandOfficeRow
                          {
                              DemandId = g.Key,
                              Offices = g.Count(),
                              Appropriated = g.Count(x => x.Is_Appropriated),
                              Saved = g.Count(x => x.Is_Recovery_Saved)
                          }).ToListAsync();
        }

        public async Task<List<DashboardDepositRow>> GetDepositBalancesAsync(string brCode, DateTime asOn)
        {
            var end = End(asOn);
            return await (from t in CSISContext.Deposit_Trn
                          where t.BrCode == brCode && t.Is_Active && t.Trn_Date < end
                          group t by new { t.Deposit_Id, t.Mem_Id } into g
                          select new DashboardDepositRow
                          {
                              Id = g.Key.Deposit_Id,
                              AccountId = g.Key.Mem_Id,
                              Balance = g.Sum(x => x.Receipt_Amount) - g.Sum(x => x.Paid_Amount)
                          }).ToListAsync();
        }

        public async Task<List<DashboardNameRow>> GetDepositNamesAsync(string brCode)
        {
            return await (from d in CSISContext.Deposit_Masters
                          where d.BrCode == brCode
                          select new DashboardNameRow { Id = d.Deposit_Id, Name = d.Deposit_Name ?? "" }).ToListAsync();
        }

        public async Task<List<DashboardDepositRow>> GetTermDepositBalancesAsync(string brCode, DateTime asOn)
        {
            var end = End(asOn);
            return await (from m in CSISContext.TermDeposit_Master
                          join t in CSISContext.TermDeposit_Trn on m.TD_Id equals t.TD_Id
                          where m.BrCode == brCode && t.BrCode == brCode
                                && !m.TD_Delete && !m.AccountClosed && m.Voc_Status == "V"
                                && !t.TD_Delete && t.Voc_Status == "V"
                                && t.Trn_Date < end
                          group t by new { m.TDScheme_Id, m.TD_Id } into g
                          select new DashboardDepositRow
                          {
                              Id = g.Key.TDScheme_Id,
                              AccountId = g.Key.TD_Id,
                              Balance = g.Sum(x => x.DepositReceiptAmount) - g.Sum(x => x.DepositPaidAmount)
                          }).ToListAsync();
        }

        public async Task<List<DashboardNameRow>> GetTermDepositSchemeNamesAsync(string brCode)
        {
            return await (from s in CSISContext.TermDeposit_Schemes
                          where s.BrCode == brCode
                          select new DashboardNameRow { Id = s.TDScheme_Id, Name = s.TDScheme_Name ?? "" }).ToListAsync();
        }

        public async Task<List<DashboardLedgerBalance>> GetCashAndBankLedgersAsync(string brCode)
        {
            var cash = await (from g in CSISContext.Map_General
                              join l in CSISContext.Fin_Ledger on g.Cash_Led_Id equals l.Led_Id
                              where g.BrCode == brCode && l.BrCode == brCode
                              select new DashboardLedgerBalance { LedgerId = l.Led_Id, LedgerName = l.Led_Name ?? "Cash", IsCash = true })
                             .ToListAsync();

            var banks = await (from b in CSISContext.Map_Banks
                               join l in CSISContext.Fin_Ledger on b.Led_Id equals l.Led_Id
                               where b.BrCode == brCode && l.BrCode == brCode && !l.Led_Delete
                               orderby b.Led_Id
                               select new DashboardLedgerBalance { LedgerId = b.Led_Id, LedgerName = b.Led_Name ?? l.Led_Name ?? "", IsCash = false })
                              .ToListAsync();

            return cash.Concat(banks).GroupBy(x => x.LedgerId).Select(g => g.First()).ToList();
        }
    }
}
