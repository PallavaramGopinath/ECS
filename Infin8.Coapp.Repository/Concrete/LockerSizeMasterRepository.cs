using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
//using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class LockerSizeMasterRepository : Repository<Locker_Size_Master>, ILockerSizeMasterRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public LockerSizeMasterRepository(DbContext context) : base(context)
        {
        }
        public async Task<List<LockerSizeDto>> GetLockerSizesAsync(string brCode)
        {
            var sizes = await (from s in CSISContext.Locker_Size_Master
                               where s.BrCode == brCode
                               select new LockerSizeDto
                               {
                                   Id = s.Id,
                                   SizeCode = s.Size_Code,
                                   SizeName = s.Size_Name,
                                   DepositAmount = s.Deposit_Amount,
                                   InterestRate = s.Interest_Rate,
                                   RentAmount = s.Rent_Amount,
                                   IsActive = s.Is_Active,
                                   DisplayOrder = s.Display_Order
                               }).AsNoTracking().ToListAsync();

            var counts = await (from l in CSISContext.Lockers
                                where l.BrCode == brCode
                                group l by l.Size_Id into g
                                select new { SizeId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.SizeId, x => x.Count);
            foreach (var size in sizes)
                size.LockerCount = counts.GetValueOrDefault(size.Id);
            return sizes;
        }

        public Task<Locker_Size_Master?> GetLockerSizeAsync(decimal id, string brCode) =>
            (from s in CSISContext.Locker_Size_Master
             where s.Id == id && s.BrCode == brCode
             select s).SingleOrDefaultAsync();

        /// <summary>Serialises size writes: the MAX+1 id and the duplicate check. Needs an open transaction.</summary>
        public async Task LockSizesAsync() =>
            await CSISContext.Database.ExecuteSqlRawAsync("LOCK TABLE locker_size_master IN SHARE ROW EXCLUSIVE MODE");

        public Task<bool> SizeNameExistsAsync(string brCode, string sizeName, decimal excludeId)
        {
            var name = sizeName.Trim().ToLower();
            return (from s in CSISContext.Locker_Size_Master
                    where s.BrCode == brCode && s.Id != excludeId && s.Is_Active
                          && s.Size_Name != null && s.Size_Name.Trim().ToLower() == name
                    select s.Id).AnyAsync();
        }

        public async Task<decimal> NextSizeIdAsync(string brCode)
        {
            var branchMax = await (from s in CSISContext.Locker_Size_Master
                                   where s.BrCode == brCode
                                   select (decimal?)s.Id).MaxAsync();
            var id = BranchSequence.Next(branchMax, brCode);
            if (await (from s in CSISContext.Locker_Size_Master where s.Id == id select s.Id).AnyAsync())
                throw new ArgumentException("The next size number is already used by another branch.");
            return id;
        }

        public async Task<int> NextDisplayOrderAsync(string brCode) =>
            (await (from s in CSISContext.Locker_Size_Master
                    where s.BrCode == brCode
                    select (int?)s.Display_Order).MaxAsync() ?? 0) + 1;

        public Task AddLockerSizeAsync(Locker_Size_Master size) => AddAsync(size);
    }
}
