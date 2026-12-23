using System.Linq.Expressions;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// Last id used in a branch's own number range (see <see cref="BranchScopedId"/>). Pass the whole table, not
    /// the branch's rows: a branch can own rows numbered outside its range (which would make the range look
    /// exhausted), and another branch's row can occupy a number inside it (which would collide).
    /// </summary>
    internal static class BranchIdRange
    {
        public static Task<decimal?> LastIdInRangeAsync<T>(this IQueryable<T> table, string brCode,
            Expression<Func<T, decimal>> id) where T : class
        {
            decimal floor = BranchScopedId.Floor(brCode);
            decimal limit = floor + BranchScopedId.MaxRunningNumber;
            return table.Select(id).Where(v => v >= floor && v <= limit).MaxAsync(v => (decimal?)v);
        }
    }
}
