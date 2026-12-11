using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository
{
    public class ReferenceRepository : Repository<Refer_Data>, IReferenceRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public ReferenceRepository(CSISContext context) : base(context) { }

        public Task<List<DropdownItem>> GetReferenceItems(int refType, string brCode, bool factoryRec) =>
            (from r in CSISContext.Refer_Data.AsNoTracking()
             where r.ReferType == refType && r.BrCode == brCode && !r.ReferDelete
                   && r.ReferFactoryRecovery == factoryRec
             orderby r.ReferName
             select new DropdownItem { Value = r.ReferId.ToString(), Text = r.ReferName }).ToListAsync();

        // Held until the handler commits: serializes MAX+1 allocation and duplicate-name checks.
        public async Task LockReferencesAsync() =>
            await CSISContext.Database.ExecuteSqlRawAsync("LOCK TABLE refer_data IN SHARE ROW EXCLUSIVE MODE");

        public async Task AddReference(Refer_Data referData)
        {
            await CheckDuplicateAsync(referData);
            // ReferId is the global primary key, including rows belonging to other branches.
            referData.ReferId = (await CSISContext.Refer_Data.MaxAsync(x => (decimal?)x.ReferId) ?? 0) + 1;
            referData.ReferDelete = false;
            await AddAsync(referData);
        }

        public async Task EditReference(Refer_Data referData)
        {
            var existing = await CSISContext.Refer_Data.SingleOrDefaultAsync(
                x => x.BrCode == referData.BrCode && x.ReferId == referData.ReferId);
            if (existing == null) throw new KeyNotFoundException("Reference not found in this branch.");
            if (existing.ReferDelete) throw new ArgumentException("This reference has already been deleted.");
            if (existing.ReferType != referData.ReferType)
                throw new ArgumentException("The type of an existing reference cannot be changed.");

            if (referData.ReferDelete)
            {
                if (await IsUsedAsync(existing))
                    throw new ArgumentException("This reference is in use and cannot be deleted.");
                existing.ReferDelete = true;
                return;
            }

            await CheckDuplicateAsync(referData);
            existing.ReferName = referData.ReferName;
            existing.ReferNotes = referData.ReferNotes;
            existing.ReferFactoryRecovery = referData.ReferFactoryRecovery;
        }

        private async Task CheckDuplicateAsync(Refer_Data data)
        {
            var name = data.ReferName!.ToLower();
            if (await CSISContext.Refer_Data.AnyAsync(x => x.BrCode == data.BrCode &&
                x.ReferType == data.ReferType && x.ReferId != data.ReferId && !x.ReferDelete &&
                x.ReferName != null && x.ReferName.Trim().ToLower() == name))
                throw new ArgumentException("An active reference with this name already exists for this type.");
        }

        private async Task<bool> IsUsedAsync(Refer_Data data)
        {
            var members = CSISContext.mem_master.Where(x => x.brcode == data.BrCode && !x.memberdelete);
            var id = data.ReferId;
            switch (data.ReferType)
            {
                case 1: return await members.AnyAsync(x => x.comm_id == id);
                case 2: return await members.AnyAsync(x => x.designation_id == id);
                case 3:
                    return await members.AnyAsync(x => x.office_id == id) ||
                        await CSISContext.Mem_Demand_Status.AnyAsync(x => x.BrCode == data.BrCode && x.Office_Id == id && x.is_Active);
                case 4: return await members.AnyAsync(x => x.caste_id == id);
                case 5: return await members.AnyAsync(x => x.occ_id == id);
                case 6: return await members.AnyAsync(x => x.religion_id == id);
                case 7:
                    return await CSISContext.Loan_Master.AnyAsync(x => x.BrCode == data.BrCode && !x.Loan_Delete && x.Mort_Sro == id);
                case 8: return await members.AnyAsync(x => x.prearea_id == id || x.perarea_id == id);
                // Jewel loan ornaments retain the name rather than the reference id.
                case 12:
                    return await CSISContext.JL_Ornments.AnyAsync(x => x.BrCode == data.BrCode && !x.JLO_Delete && x.JLO_Name == data.ReferName);
                default: return false;
            }
        }

        public Task<List<Refer_Data>> GetReferences(string brCode) =>
            CSISContext.Refer_Data.AsNoTracking().Where(x => x.BrCode == brCode)
                .OrderBy(x => x.ReferType).ThenBy(x => x.ReferName).ToListAsync();
    }
}
