using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

/// <summary>Shared event persistence inside the caller's branch transaction.</summary>
public abstract class EcsInterestPostingRepository(CSISContext context)
{
    protected CSISContext db { get; } = context;

    public void Stage<T>(IEnumerable<T> records) where T : class
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Interest requires an active transaction.");
        db.Set<T>().AddRange(records);
    }

    public async Task VerifyAsync(string branch, IReadOnlyList<EcsInterestEvent> expected)
    {
        if (expected.Count == 0) return;
        var ids = expected.Select(x => x.Event_Id).ToArray();
        var saved = await db.EcsInterestEvent.AsNoTracking()
            .Where(e => e.BrCode == branch && ids.Contains(e.Event_Id))
            .Select(e => new { e.Event_Id, e.Amount, e.Head, e.Ledger_Id, e.Stream_Id })
            .ToDictionaryAsync(x => x.Event_Id);
        var streams = expected.Select(x => x.Stream_Id).Distinct().ToArray();
        var coverage = await db.EcsInterestCoverage.AsNoTracking()
            .Where(c => c.BrCode == branch && streams.Contains(c.Stream_Id))
            .ToDictionaryAsync(c => c.Stream_Id);
        foreach (var e in expected)
            if (!saved.TryGetValue(e.Event_Id, out var row) || row.Amount != e.Amount || row.Head != e.Head
                || row.Ledger_Id != e.Ledger_Id || row.Stream_Id != e.Stream_Id)
                throw new InvalidOperationException($"Interest reconciliation failed for {branch}, event {e.Event_Id}.");
        foreach (var group in expected.GroupBy(e => e.Stream_Id))
        {
            var last = group.MaxBy(e => e.Period_End)!;
            if (!coverage.TryGetValue(group.Key, out var c) || c.First_Uncovered != last.Period_End
                || c.Exact_Accumulated != last.Exact_Target || c.Posted_Target != last.Posted_Target)
                throw new InvalidOperationException($"Coverage reconciliation failed for {branch}, stream {group.Key}.");
        }
    }
}
