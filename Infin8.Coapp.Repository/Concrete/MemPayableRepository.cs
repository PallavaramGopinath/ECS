using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class MemPayableRepository : Repository<Mem_Payable>, IMemPayableRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public MemPayableRepository(DbContext context) : base(context)
        {
        }

        public async Task<bool> AddMemPayableAsync(Mem_Payable memPayable)
        {
            bool result = false;
            try
            {
                decimal maxId = await CSISContext.Mem_Payable.MaxAsync(x => x.Pble_Id);
                maxId++;
                memPayable.Pble_Id = maxId;
                await AddAsync(memPayable);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Dividend calculation data not saved");
            }
            return result;
        }

        public async Task<bool> EditMemPayableAsync(Mem_Payable memPayable)
        {
            bool result = false;
            try
            {
                memPayable.Pble_Delete = true;
                await EditAsync(memPayable);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Dividend calculation data not modified");
            }
            return result;
        }

        public async Task<MemberDividendRunVM> CalculateDividendAsync(DtoDividendCalculation calculation)
        {
            var branch = calculation.BrCode!;
            var from = calculation.FromDate.Date;
            var through = calculation.ToDate.Date;
            var end = through.AddDays(1);
            var periods = CSISContext.Mem_Payable_Master.Where(p => p.BrCode == branch && p.PbleType == 1 && !p.Master_Delete);
            if (await periods.AnyAsync(p => p.FromDate < end && p.ToDate >= from))
                return new MemberDividendRunVM(0, 0, 0);

            var closedDates = await MemberDepositPaymentRepository.ApprovedCancellations(CSISContext, branch)
                .GroupBy(s => s.MemberId).Select(g => new { MemberId = g.Key, Date = g.Max(s => s.Date) })
                .ToDictionaryAsync(s => s.MemberId, s => s.Date);
            var members = await CSISContext.mem_master.AsNoTracking().Where(m => m.brcode == branch && m.membertype == 1
                && !m.memberdelete).OrderBy(m => m.mem_id).Select(m => new { m.mem_id, m.accountcloseddate }).ToListAsync();
            var shares = await CSISContext.Mem_Trn.AsNoTracking().Where(t => t.BrCode == branch && t.Trn_Type == 3
                && t.Led_Id == calculation.Ledger_Id && !t.MemTrn_Delete && t.Voc_Status == "V" && t.Trn_Date < end
                && (t.Rpt_Amt != 0 || t.Pmt_Amt != 0)).OrderBy(t => t.Trn_Date).ThenBy(t => t.Trn_SlNo)
                .Select(t => new { t.Mem_Id, t.Trn_Date, t.Rpt_Amt, t.Pmt_Amt }).ToListAsync();
            var history = shares.ToLookup(t => t.Mem_Id);
            var floor = BranchScopedId.Floor(branch);
            var limit = floor + BranchScopedId.MaxRunningNumber;
            var lastPeriod = await CSISContext.Mem_Payable_Master
                .Where(p => p.PbleMaster_Id >= floor && p.PbleMaster_Id <= limit)
                .MaxAsync(p => (decimal?)p.PbleMaster_Id);
            var periodId = BranchScopedId.Next(branch, lastPeriod);
            var lastRow = await CSISContext.Mem_Payable.Where(p => p.Pble_Id >= floor && p.Pble_Id <= limit)
                .MaxAsync(p => (decimal?)p.Pble_Id) ?? floor;
            var rows = new List<Mem_Payable>();
            var memberCount = 0;

            foreach (var member in members)
            {
                DateTime? closed = closedDates.TryGetValue(member.mem_id, out var cancellation) ? cancellation : member.accountcloseddate;
                var cutoff = closed.HasValue && closed.Value.Date < through ? closed.Value.Date.AddDays(1) : end;
                if (cutoff <= from) continue;

                var movements = history[member.mem_id].GroupBy(t => t.Trn_Date.Date).ToList();
                decimal balance = movements.Where(g => g.Key < from).Sum(g => g.Sum(t => (decimal)t.Rpt_Amt - (decimal)t.Pmt_Amt));
                decimal accumulated = 0;
                var on = from;
                int serial = 0;
                var details = new List<Mem_Payable>();
                foreach (var movement in movements.Where(g => g.Key >= from && g.Key < cutoff))
                {
                    var receipts = movement.Sum(t => (decimal)t.Rpt_Amt);
                    var payments = movement.Sum(t => (decimal)t.Pmt_Amt);
                    Add(movement.Key, receipts, payments, (movement.Key - on).Days);
                    on = movement.Key;
                }
                Add(cutoff, 0, 0, (cutoff - on).Days);
                if (details.Sum(p => p.Interest_Amount) <= 0) continue;
                rows.AddRange(details);
                memberCount++;

                void Add(DateTime date, decimal receipts, decimal payments, int days)
                {
                    var roundedBefore = decimal.Round(accumulated, 0, MidpointRounding.AwayFromZero);
                    accumulated += Math.Max(0, balance) * (decimal)calculation.Roi * days / 36500;
                    var amount = (int)(decimal.Round(accumulated, 0, MidpointRounding.AwayFromZero) - roundedBefore);
                    balance += receipts - payments;
                    lastRow = BranchScopedId.Next(branch, lastRow);
                    details.Add(new Mem_Payable
                    {
                        Pble_Id = lastRow, PbleMaster_Id = periodId, Mem_Id = member.mem_id,
                        Trn_Date = date == cutoff ? date.AddDays(-1) : date, Receipt_Amount = (int)receipts,
                        Payment_Amount = (double)payments, Closing_Balance = (double)balance,
                        NoOfDays = days, Interest_Amount = amount, Pble_SlNo = ++serial, Pble_Status = "C",
                        BrCode = branch, Usr_Id = calculation.CreatedBy, Yr_Id = calculation.YrId
                    });
                }
            }
            if (rows.Count == 0) return new MemberDividendRunVM(0, 0, 0);

            CSISContext.Mem_Payable_Master.Add(new Mem_Payable_Master
            {
                PbleMaster_Id = periodId, PbleType = 1, Led_Id = calculation.Ledger_Id, FromDate = from, ToDate = through,
                Calculate_Date = calculation.CalculatedDate, ROI_Pble = calculation.Roi, Master_Status = "C",
                Calc_YrId = calculation.YrId, Yr_Id = calculation.YrId, Usr_Id = calculation.CreatedBy, BrCode = branch
            });
            CSISContext.Mem_Payable.AddRange(rows);
            return new MemberDividendRunVM(periodId, memberCount, rows.Sum(row => (decimal)row.Interest_Amount));
        }

        public async Task<bool> DiscardPendingDividendAsync(decimal periodId, string branch)
        {
            var period = await CSISContext.Mem_Payable_Master.SingleOrDefaultAsync(p => p.BrCode == branch
                && p.PbleMaster_Id == periodId && p.PbleType == 1 && !p.Master_Delete && p.Master_Status == "C");
            if (period == null) return false;

            var rows = await CSISContext.Mem_Payable.Where(p => p.BrCode == branch && p.PbleMaster_Id == periodId
                && !p.Pble_Delete).ToListAsync();
            if (rows.Any(p => p.Pble_Status != "C") || await CSISContext.Mem_Trn.AnyAsync(t => t.BrCode == branch
                && t.PbleMaster_Id == periodId && t.Trn_Type == 3 && !t.MemTrn_Delete && t.Voc_Status == "V"))
                return false;

            foreach (var row in rows) row.Pble_Delete = true;
            period.Master_Delete = true;
            return true;
        }

        public async Task<MemberDividendRunVM> TransferDividendAsync(DtoDividendCalculation calculation)
        {
            var branch = calculation.BrCode!;
            var period = await CSISContext.Mem_Payable_Master.SingleOrDefaultAsync(p => p.BrCode == branch
                && p.PbleType == 1 && !p.Master_Delete && p.Master_Status == "C"
                && p.FromDate == calculation.FromDate.Date && p.ToDate == calculation.ToDate.Date);
            if (period == null) return new MemberDividendRunVM(0, 0, 0);

            var rows = await CSISContext.Mem_Payable.Where(p => p.BrCode == branch && p.PbleMaster_Id == period.PbleMaster_Id
                && !p.Pble_Delete && p.Pble_Status == "C").ToListAsync();
            if (rows.Count == 0) return new MemberDividendRunVM(0, 0, 0);
            var credits = rows.GroupBy(p => p.Mem_Id).Select(g => new Mem_Trn
                {
                    Mem_Id = g.Key, Trn_Type = 3, Led_Id = period.Led_Id, Trn_Date = calculation.TransferedDate,
                    IntCalc_Amt = g.Sum(p => p.Interest_Amount), IntCalc_Date = g.Max(p => p.Trn_Date),
                    Status = "I", PbleMaster_Id = period.PbleMaster_Id, Usr_Id = calculation.CreatedBy,
                    Yr_Id = calculation.YrId, BrCode = branch, Voc_Status = "V"
                }).Where(t => t.IntCalc_Amt > 0).ToList();
            await new MemberDepositPaymentRepository(CSISContext).AddMemberRowsAsync(credits, branch);
            foreach (var row in rows) row.Pble_Status = "T";
            period.Master_Status = "T";
            period.Transfered_Date = calculation.TransferedDate;
            return new MemberDividendRunVM(period.PbleMaster_Id, credits.Count, credits.Sum(row => (decimal)row.IntCalc_Amt));
        }
    }
}
