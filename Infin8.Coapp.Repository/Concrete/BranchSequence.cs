using System.Globalization;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// Ids of the locker master tables: the branch code followed by a 7-digit running number
    /// (<c>110050000001</c>, <c>14290000001</c>), as in the seeded data. Callers hold a table lock.
    /// </summary>
    internal static class BranchSequence
    {
        const decimal MaxNumeric12 = 999_999_999_999m;
        const decimal RunningNumbers = 9_999_999m;

        public static decimal Next(decimal? branchMax, string brCode)
        {
            if (string.IsNullOrEmpty(brCode) || !brCode.All(char.IsAsciiDigit))
                throw new ArgumentException("This branch code cannot be used to number new records.");
            var seed = decimal.Parse(brCode + "0000000", CultureInfo.InvariantCulture);
            var next = Math.Max(branchMax ?? 0, seed) + 1;
            if (next > seed + RunningNumbers || next > MaxNumeric12)
                throw new ArgumentException("No more record numbers are available for this branch.");
            return next;
        }
    }
}
