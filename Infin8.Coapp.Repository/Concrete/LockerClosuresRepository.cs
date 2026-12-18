using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infin8.Coapp.Repository
{
    /// <summary>Locker Closure, acc 57 (specs/lockers/02-locker-closure.md). Writes only change the tracker; the caller saves.</summary>
    internal class LockerClosuresRepository : Repository<Locker_Closures>, ILockerClosuresRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public LockerClosuresRepository(DbContext context) : base(context)
        {
        }

        public async Task<List<LockerClosureBalanceDto>> GetActiveAllotmentsAsync(decimal memId, string brCode)
        {
            var lines = await (from a in CSISContext.Locker_Allotments
                               join l in CSISContext.Lockers
                                   on new { Id = a.Locker_Id, a.BrCode } equals new { l.Id, l.BrCode }
                               join s in CSISContext.Locker_Size_Master
                                   on new { Id = l.Size_Id, l.BrCode } equals new { s.Id, s.BrCode } into sizes
                               from s in sizes.DefaultIfEmpty()
                               where a.Customer_Id == memId && a.BrCode == brCode && a.Status == LockerStatuses.ActiveAllotment
                               orderby a.Allotment_Date, a.Id
                               select new LockerClosureBalanceDto
                               {
                                   AllotmentId = a.Id,
                                   LockerId = a.Locker_Id,
                                   LockerNumber = l.Locker_Number,
                                   SizeName = s == null ? null : s.Size_Name,
                                   RentAmount = s == null ? 0 : s.Rent_Amount,
                                   AllotmentDate = a.Allotment_Date,
                                   DepositId = (decimal?)a.Td_Id ?? 0,   // td_id is nullable in the table
                                   InterestRate = a.Interest_Rate
                               }).AsNoTracking().ToListAsync();
            if (lines.Count == 0) return lines;

            var allotmentIds = lines.Select(x => x.AllotmentId).ToList();
            var rent = await (from r in CSISContext.Locker_Rent_Adjustments
                              where allotmentIds.Contains(r.Allotment_Id) && r.BrCode == brCode
                              group r by r.Allotment_Id into g
                              select new
                              {
                                  AllotmentId = g.Key,
                                  Receivable = g.Sum(x => x.Rent_Receivable),
                                  Received = g.Sum(x => x.Rent_Received)
                              }).AsNoTracking().ToDictionaryAsync(x => x.AllotmentId);
            foreach (var line in lines)
            {
                if (rent.TryGetValue(line.AllotmentId, out var r))
                {
                    line.RentReceivable = r.Receivable;
                    line.RentReceived = r.Received;
                }
            }
            return lines;
        }

        public async Task<Dictionary<decimal, LockerClosureDeposit>> GetDepositsAsync(IEnumerable<decimal> tdIds, string brCode)
        {
            var ids = tdIds.Where(x => x != 0).Distinct().ToList();
            if (ids.Count == 0) return new();

            var masters = await (from t in CSISContext.TermDeposit_Master
                                 where ids.Contains(t.TD_Id) && t.BrCode == brCode
                                 select new { t.TD_Id, t.TD_No, t.Mem_Id, t.TDScheme_Id, t.ValueDate, t.RateOfInterest, t.AccountClosed, t.TD_Delete, t.LienMarked })
                                .AsNoTracking().ToListAsync();
            var sums = await (from r in CSISContext.TermDeposit_Trn
                              where ids.Contains(r.TD_Id) && r.BrCode == brCode && !r.TD_Delete && r.Voc_Status == "V"
                              group r by r.TD_Id into g
                              select new
                              {
                                  TdId = g.Key,
                                  Received = g.Sum(x => x.DepositReceiptAmount),
                                  Paid = g.Sum(x => x.DepositPaidAmount),
                                  Calculated = g.Sum(x => x.InterestCalculatedAmount),
                                  InterestPaid = g.Sum(x => x.InterestPaidAmount)
                              }).AsNoTracking().ToDictionaryAsync(x => x.TdId);

            return masters.ToDictionary(m => m.TD_Id, m =>
            {
                sums.TryGetValue(m.TD_Id, out var s);
                return new LockerClosureDeposit(m.TD_Id, m.TD_No, m.Mem_Id, m.TDScheme_Id, m.ValueDate, m.RateOfInterest,
                    m.AccountClosed, m.TD_Delete, m.LienMarked,
                    s?.Received ?? 0, s?.Paid ?? 0, s?.Calculated ?? 0, s?.InterestPaid ?? 0);
            });
        }

        public async Task<List<PendingStagingLine>> GetPendingLinesAsync(int accId, string brCode)
        {
            var pending = new[] { "I", "M" };
            var rows = await (from d in CSISContext.Staging_Details
                              join sm in CSISContext.Staging_Master on d.Staging_Id equals sm.Staging_Id
                              where d.Related_Account_Id == accId
                                    && pending.Contains(d.Staging_Status!) && pending.Contains(sm.Staging_Status!)
                                    && d.BrCode == brCode && sm.BrCode == brCode
                              select new { d.Staging_Id, d.Related_Account_Data }).AsNoTracking().ToListAsync();
            return rows.Where(x => !string.IsNullOrWhiteSpace(x.Related_Account_Data))
                .Select(x => new PendingStagingLine(x.Staging_Id, x.Related_Account_Data!)).ToList();
        }

        public Task<bool> HasClosedAllotmentAsync(decimal memId, decimal lockerId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Customer_Id == memId && a.Locker_Id == lockerId && a.BrCode == brCode && a.Status == LockerStatuses.ClosedAllotment
             select a.Id).AnyAsync();

        /// <summary>The unique key that 04-locker-reclosure.sql drops.</summary>
        const string OneClosedPerMemberKey = "locker_allotments_customer_id_locker_id_status_key";

        /// <summary>Set once the key is seen gone; it is not put back, so the lookup is skipped from then on.</summary>
        static bool _oneClosedRuleDropped;

        public async Task<bool> OneClosedAllotmentRuleAppliesAsync()
        {
            if (_oneClosedRuleDropped) return false;
            var database = CSISContext.Database;
            await database.OpenConnectionAsync();
            try
            {
                await using var command = database.GetDbConnection().CreateCommand();
                command.CommandText = "select exists (select 1 from pg_constraint " +
                                      "where conrelid = 'locker_allotments'::regclass and conname = @name)";
                command.Parameters.Add(new NpgsqlParameter("@name", OneClosedPerMemberKey));
                bool applies = await command.ExecuteScalarAsync() is true;
                if (!applies) _oneClosedRuleDropped = true;
                return applies;
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        }

        public Task<bool> OtherActiveAllotmentExistsAsync(decimal lockerId, decimal allotmentId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Locker_Id == lockerId && a.Id != allotmentId && a.BrCode == brCode && a.Status == LockerStatuses.ActiveAllotment
             select a.Id).AnyAsync();

        public Task<string?> GetAllotmentStatusAsync(decimal allotmentId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Id == allotmentId && a.BrCode == brCode
             select a.Status).AsNoTracking().FirstOrDefaultAsync();

        public Task<Locker_Allotments?> GetAllotmentAsync(decimal allotmentId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Id == allotmentId && a.BrCode == brCode
             select a).SingleOrDefaultAsync();

        public Task<TermDeposit_Master?> GetTermDepositAsync(decimal tdId, string brCode) =>
            (from t in CSISContext.TermDeposit_Master
             where t.TD_Id == tdId && t.BrCode == brCode
             select t).SingleOrDefaultAsync();

        public async Task<(decimal LedId, decimal IntLedId)?> GetSchemeLedgersAsync(long schemeId)
        {
            var scheme = await (from s in CSISContext.TermDeposit_Schemes
                                where s.TDScheme_Id == schemeId
                                select new { s.Led_Id, s.IntLed_Id }).AsNoTracking().SingleOrDefaultAsync();
            return scheme == null ? null : (scheme.Led_Id, scheme.IntLed_Id);
        }

        public async Task AddLockerClosureAsync(Locker_Closures closure)
        {
            decimal dbMax = await CSISContext.Locker_Closures.MaxAsync(x => (decimal?)x.Id) ?? 0;
            decimal localMax = CSISContext.Locker_Closures.Local.Select(x => x.Id).DefaultIfEmpty(0).Max();
            decimal maxId = Math.Max(dbMax, localMax);
            if (maxId == 0) decimal.TryParse(closure.BrCode + "0000000", out maxId);
            closure.Id = maxId + 1;
            await AddAsync(closure);
        }
    }
}
