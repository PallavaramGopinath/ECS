using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class LockersRepository : Repository<Lockers>, ILockersRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public LockersRepository(DbContext context) : base(context)
        {
        }
        #region Locker Master
        public async Task<List<LockerMasterDto>> GetLockerMasterListAsync(string brCode)
        {
            var lockers = await (from l in CSISContext.Lockers
                                 join s in CSISContext.Locker_Size_Master
                                     on new { Id = l.Size_Id, l.BrCode } equals new { s.Id, s.BrCode } into sizes
                                 from s in sizes.DefaultIfEmpty()
                                 join st in CSISContext.Locker_Status_Master on l.Status equals st.Status_Code into statuses
                                 from st in statuses.DefaultIfEmpty()
                                 where l.BrCode == brCode
                                 select new LockerMasterDto
                                 {
                                     Id = l.Id,
                                     LockerNumber = l.Locker_Number,
                                     SizeId = l.Size_Id,
                                     SizeName = s == null ? null : s.Size_Name,
                                     SizeIsActive = s != null && s.Is_Active,
                                     DepositAmount = s == null ? 0 : s.Deposit_Amount,
                                     RentAmount = s == null ? 0 : s.Rent_Amount,
                                     InterestRate = s == null ? 0 : s.Interest_Rate,
                                     Status = l.Status,
                                     StatusName = st == null ? l.Status : st.Status_Name
                                 }).AsNoTracking().ToListAsync();

            var allotments = await (from a in CSISContext.Locker_Allotments
                                    where a.BrCode == brCode
                                    select new { a.Locker_Id, a.Status }).Distinct().AsNoTracking().ToListAsync();
            var allotted = allotments.Select(a => a.Locker_Id).ToHashSet();
            var active = allotments.Where(a => a.Status == LockerStatuses.ActiveAllotment).Select(a => a.Locker_Id).ToHashSet();
            foreach (var locker in lockers)
            {
                locker.HasAllotmentHistory = allotted.Contains(locker.Id);
                locker.HasActiveAllotment = active.Contains(locker.Id);
            }
            return lockers;
        }

        /// <summary>Serialises locker master writes: the MAX+1 id and the duplicate check. Needs an open transaction.</summary>
        public async Task LockLockersAsync() =>
            await CSISContext.Database.ExecuteSqlRawAsync("LOCK TABLE lockers IN SHARE ROW EXCLUSIVE MODE");

        public Task<Lockers?> GetLockerAsync(decimal id, string brCode) =>
            (from l in CSISContext.Lockers
             where l.Id == id && l.BrCode == brCode
             select l).SingleOrDefaultAsync();

        public Task<bool> LockerNumberExistsAsync(string brCode, string lockerNumber, decimal excludeId)
        {
            var number = lockerNumber.Trim().ToLower();
            return (from l in CSISContext.Lockers
                    where l.BrCode == brCode && l.Id != excludeId
                          && l.Locker_Number != null && l.Locker_Number.Trim().ToLower() == number
                    select l.Id).AnyAsync();
        }

        public async Task<decimal> NextLockerIdAsync(string brCode)
        {
            var branchMax = await (from l in CSISContext.Lockers
                                   where l.BrCode == brCode
                                   select (decimal?)l.Id).MaxAsync();
            var id = BranchSequence.Next(branchMax, brCode);
            if (await (from l in CSISContext.Lockers where l.Id == id select l.Id).AnyAsync())
                throw new ArgumentException("The next locker number is already used by another branch.");
            return id;
        }

        public Task AddLockerAsync(Lockers locker) => AddAsync(locker);

        public void RemoveLocker(Lockers locker) => Delete(locker);

        public Task<bool> HasActiveAllotmentAsync(decimal lockerId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Locker_Id == lockerId && a.BrCode == brCode && a.Status == LockerStatuses.ActiveAllotment
             select a.Id).AnyAsync();

        public Task<bool> HasAnyAllotmentAsync(decimal lockerId, string brCode) =>
            (from a in CSISContext.Locker_Allotments
             where a.Locker_Id == lockerId && a.BrCode == brCode
             select a.Id).AnyAsync();

        /// <summary>The JSON of every pending (I/M) locker allotment staging line of the branch.</summary>
        public async Task<List<string>> GetPendingAllotmentDataAsync(string brCode)
        {
            var pending = new[] { "I", "M" };
            var rows = await (from d in CSISContext.Staging_Details
                              join sm in CSISContext.Staging_Master on d.Staging_Id equals sm.Staging_Id
                              where d.Related_Account_Id == LockerStatuses.AllotmentAccountId
                                    && pending.Contains(d.Staging_Status!) && pending.Contains(sm.Staging_Status!)
                                    && d.BrCode == brCode && sm.BrCode == brCode
                              select d.Related_Account_Data).AsNoTracking().ToListAsync();
            return rows.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList();
        }
        #endregion

        public async Task<List<LockerLookupDto>> GetAvailableLockerList(string brCode)
        {
            List<LockerLookupDto> lockers = new();
            try
            {
                var query = await (from l in CSISContext.Lockers
                                   join s in CSISContext.Locker_Size_Master on l.Size_Id equals s.Id
                                   where l.BrCode == brCode && s.BrCode == brCode
                           && l.Status == LockerStatuses.Vacant
                           // a Vacant locker that still has an Active allotment is not free (specs/lockers/02 §7)
                           && !(from a in CSISContext.Locker_Allotments
                                where a.Locker_Id == l.Id && a.BrCode == brCode && a.Status == LockerStatuses.ActiveAllotment
                                select a.Id).Any()
                                   select new LockerLookupDto
                                   {
                                       Id = l.Id,
                                       LockerNumber = l.Locker_Number!,
                                       Size = s.Size_Name!,
                                       DepositAmount = s.Deposit_Amount,
                                       InterestRate = s.Interest_Rate,
                                       RentAmount = s.Rent_Amount,
                                       Status = l.Status!
                                   }).ToListAsync();
                if (query != null && query.Count > 0)
                {
                    lockers = query.ToList();
                }
            }
            catch (Exception)
            {
                lockers = new();
            }
            return lockers;
        }

        public async Task<bool> UpdateLockerStatusAsAllotted(decimal lockerId, string brCode)
        {
            bool isUpdated = false;
            try
            {
                var locker = await CSISContext.Lockers.Where(x => x.Id == lockerId && x.BrCode == brCode).FirstOrDefaultAsync();
                if (locker != null)
                {
                    locker.Status = "Allotted";
                    CSISContext.Lockers.Update(locker);
                    await CSISContext.SaveChangesAsync();
                    isUpdated = true;
                }
            }
            catch (Exception)
            {
                isUpdated = false;
            }
            return isUpdated;
        }
    }
}
