using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// ECS society onboarding (spec 37). The gate flag gen_bank_name.is_onboarding_complete is deliberately not mapped on
    /// <see cref="Gen_Bank_Name"/>: every GetSocietyData call would then fail on a database where 37-onboarding.sql has not
    /// been run. It is read here with plain SQL instead, and a missing column counts as "complete".
    /// </summary>
    public class OnboardingRepository : Repository<Gen_Bank_Name>, IOnboardingRepository
    {
        /// <summary>Postgres "undefined_column": the database has not had 37-onboarding.sql yet.</summary>
        const string UndefinedColumn = "42703";

        /// <summary>
        /// After a missing column is seen, skip the query for this long, so a database without the column does not raise
        /// (and log) an error on every request. Running the script is picked up within this time, without a restart.
        /// </summary>
        static readonly TimeSpan MissingColumnRecheck = TimeSpan.FromMinutes(5);
        static DateTime _skipUntilUtc = DateTime.MinValue;

        public CSISContext CSISContext => (CSISContext)Context;

        public OnboardingRepository(DbContext context) : base(context)
        {
        }

        public async Task<bool> IsOnboardingCompleteAsync(string? brCode)
        {
            if (string.IsNullOrWhiteSpace(brCode) || DateTime.UtcNow < _skipUntilUtc) return true;

            var database = CSISContext.Database;
            await database.OpenConnectionAsync();
            try
            {
                await using var command = database.GetDbConnection().CreateCommand();
                // bool_and: gated if any row of the branch says false; null (no row) counts as complete.
                command.CommandText = "select bool_and(is_onboarding_complete) from gen_bank_name where brcode = @brcode";
                command.Parameters.Add(new NpgsqlParameter("@brcode", brCode));
                var value = await command.ExecuteScalarAsync();
                return value is not bool complete || complete;
            }
            catch (PostgresException ex) when (ex.SqlState == UndefinedColumn)
            {
                _skipUntilUtc = DateTime.UtcNow + MissingColumnRecheck;
                return true;
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        }
    }
}
