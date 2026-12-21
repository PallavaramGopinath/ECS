using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record MemberDepositBook(List<Deposit_Trn> Rows, Dictionary<int,Deposit_Masters> Schemes,
    ILookup<decimal,Deposit_Roi_Templates> Rates);

public sealed partial class EcsDepositInterestRepository
{
    public Task<Dictionary<decimal,mem_master>> HoldersAsync(string branch, decimal[] ids) =>
        db.mem_master.AsNoTracking().Where(m => m.brcode == branch && ids.Contains(m.mem_id))
            .Select(m => new mem_master { mem_id=m.mem_id, memberno=m.memberno, membername=m.membername })
            .ToDictionaryAsync(m => m.mem_id);

    public Task<decimal> MakerAsync(string branch, decimal stagingId) =>
        db.Staging_Master.Where(s => s.BrCode == branch && s.Staging_Id == stagingId)
            .Select(s => s.Created_By).SingleAsync();

    public Task<DateOnly?> CutoverAsync(string branch, DateOnly day) =>
        db.Ecs41Cutover.Where(x => x.BrCode == branch && x.Enabled && x.Cutover_Date <= day)
            .Select(x => (DateOnly?)x.Cutover_Date).SingleOrDefaultAsync();

    public Task<List<EcsInterestCoverage>> StreamsAsync(string branch, decimal? member = null) =>
        db.EcsInterestCoverage.AsNoTracking().Where(c => c.BrCode == branch && c.Head == "ordinary"
            && (member == null || c.Member_Id == member)
            && (c.Product == "FD" || c.Product == "CC" || c.Product == "RD" || c.Product == "D")).ToListAsync();

    public Task<List<EcsInterestEvent>> EventsAsync(string branch, long[] streams, DateOnly through) =>
        db.EcsInterestEvent.AsNoTracking().Where(e => e.BrCode == branch && streams.Contains(e.Stream_Id)
            && e.BusinessDate <= through && e.Kind != "checkpoint").ToListAsync();

    public async Task<MemberDepositBook> MembersAsync(string branch, DateTime day, decimal? member = null, bool includePenalties = false)
    {
        var rows = await db.Deposit_Trn.AsNoTracking().Where(t => t.BrCode == branch && t.Is_Active
            && t.Trn_Date < day.Date.AddDays(1) && (member == null || t.Mem_Id == member)
            && (t.Receipt_Amount != 0 || t.Paid_Amount != 0 || t.Interest_Calculated_Amount != 0 || t.Interest_Paid_Amount != 0
                || includePenalties && (t.Penal_Interest_Calculated_Amount != 0 || t.Penal_Interest_Received_Amount != 0)))
            .ToListAsync();
        var schemes = await db.Deposit_Masters.AsNoTracking().Where(d => d.BrCode == branch)
            .ToDictionaryAsync(d => d.Deposit_Id);
        var rates = await db.Deposit_Roi_Templates.AsNoTracking().Where(r => r.BrCode == branch && r.is_Active && r.Wef != null)
            .Select(r => new Deposit_Roi_Templates { Deposit_Id=r.Deposit_Id, Wef=r.Wef,
                Interest_Rate=r.Interest_Rate, is_Active=r.is_Active }).ToListAsync();
        return new(rows,schemes,rates.ToLookup(r => r.Deposit_Id));
    }

    public async Task RecordMembersAsync(string branch, List<Deposit_Trn> rows)
    {
        if (rows.Count == 0) return;
        var floor = BranchScopedId.Floor(branch);
        var all = db.Deposit_Trn.Where(x => x.BrCode == branch);
        var last = await all.Where(t => t.Trn_Id >= floor && t.Trn_Id <= floor + BranchScopedId.MaxRunningNumber)
            .MaxAsync(t => (decimal?)t.Trn_Id);
        var serials = (await all.GroupBy(t => new {t.Mem_Id,t.Deposit_Id})
            .Select(g => new {g.Key.Mem_Id,g.Key.Deposit_Id,Last=g.Max(t => t.Trn_SlNo)}).ToListAsync())
            .ToDictionary(g => (g.Mem_Id,g.Deposit_Id),g => g.Last);
        foreach (var row in rows)
        {
            var key = (row.Mem_Id,row.Deposit_Id);
            row.Trn_Id = BranchScopedId.Next(branch,last);
            last = row.Trn_Id;
            row.Trn_SlNo = serials[key] = serials.GetValueOrDefault(key)+1;
            row.BrCode = branch;
            row.Voc_Id = floor;
            row.Is_Active = true;
        }
        db.AddRange(rows);
    }
}
