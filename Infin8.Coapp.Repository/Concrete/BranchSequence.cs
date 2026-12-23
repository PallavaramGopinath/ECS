using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// Ids of the locker master tables: the branch code followed by a 7-digit running number
    /// (<c>110050000001</c>, <c>14290000001</c>), as in the seeded data. Callers hold a table lock.
    /// Pass the ids of the whole table, not the branch's rows: a branch can own rows numbered outside its range, and
    /// another branch's row can occupy a number inside it.
    /// </summary>
    internal static class BranchSequence
    {
        const decimal MaxNumeric12 = 999_999_999_999m;
        const decimal RunningNumbers = 9_999_999m;

        public static async Task<decimal> NextAsync(IQueryable<decimal> tableIds, string brCode)
        {
            if (string.IsNullOrEmpty(brCode) || !brCode.All(char.IsAsciiDigit))
                throw new ArgumentException("This branch code cannot be used to number new records.");
            var seed = decimal.Parse(brCode + "0000000", CultureInfo.InvariantCulture);
            var limit = Math.Min(seed + RunningNumbers, MaxNumeric12);
            var last = await tableIds.Where(id => id >= seed && id <= limit).MaxAsync(id => (decimal?)id);
            var next = (last ?? seed) + 1;
            if (next > limit)
                throw new ArgumentException("No more record numbers are available for this branch.");
            return next;
        }
    }
}
