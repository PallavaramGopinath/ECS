#:project ../../Infin8.Coapp.Utility/Infin8.Coapp.Utility.csproj
#:property NuGetAudit=false
// Run from the repository root with dotnet run --file specs/ecs-extension/36-deposit-interest-checks.cs
// Pure contract checks. No database connection or application settings required.
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS {description}");
}

var march = new DateTime(2026, 3, 31);
var cutoff = march.AddDays(1);
var fd = new TermDeposit_Master
{
    ValueDate = new(2026, 1, 31), MaturityDate = new(2027, 1, 31), PeriodInMonths = 12,
    DepositAmount = 100000, RateOfInterest = 7.2, InterestPayableFrequency = 1, MaturityAmount = 107200
};
var a = new EcsDepositInterestCalculator(fd, "F", false, 0, 0, null);
Check(a.Due(new(2026, 2, 27)).Count == 0 &&
    a.Due(new(2026, 3, 2)).Single() == new InterestPeriod(new(2026, 2, 28), 600), "Holiday catch-up");
Check(a.Due(march).Sum(p => p.Amount) == 1200 && a.Earned(cutoff) == 1220, "A recorded and earned");
Check(a.Due(new(2026, 6, 30)).Count == 5, "Five overdue periods");
var paid = new EcsDepositInterestCalculator(fd, "F", false, 1200, 0, march);
Check(paid.Due(march).Count == 0 && paid.Due(new(2026, 4, 30)).Single().Amount == 600, "No duplicate March due");
Check(EcsDepositInterestCalculator.Cumulative(50000, 8, new(2025, 11, 15), cutoff, 3, false) == 1503, "B quarterly");
var rd = new TermDeposit_Master
{
    ValueDate = new(2025, 4, 1), MaturityDate = new(2028, 4, 1),
    DepositAmount = 1000, PeriodInMonths = 36, RateOfInterest = 7
};
Check(new EcsDepositInterestCalculator(rd, "R", false, 0, 12000, null).Earned(cutoff) == 455 &&
    new EcsDepositInterestCalculator(rd, "R", false, 0, 11000, null).Earned(cutoff) == 385, "C actual receipts");
Check(EcsDepositInterestCalculator.Cumulative(36500, 10, new(2026, 3, 1), cutoff, 0, false) == 310, "D all of March");
Check(EcsDepositInterestCalculator.Cumulative(36500, 10, new(2028, 2, 1), new(2028, 4, 1), 0, false) == 600, "Leap day");
var start = new DateTime(2026, 1, 1);
var end = start.AddMonths(18);
var monthly = EcsDepositInterestCalculator.Cumulative(100000, 8, start, end, 1, false);
Check(monthly == Math.Round(100000m * (decimal)(Math.Pow(1 + 0.08 / 12, 18) - 1)) &&
    monthly != EcsDepositInterestCalculator.Cumulative(100000, 8, start, end, 1, true), "New and legacy monthly methods");
fd.ValueDate = new(2026, 11, 1);
fd.MaturityDate = fd.ValueDate.AddYears(1);
var migrated = new EcsDepositInterestCalculator(fd, "F", false, 276, 0, new(2026, 11, 15));
Check(migrated.Due(new(2026, 12, 1)).Single().Amount == 316, "First uncovered period");
fd.InterestPayableFrequency = 13;
fd.PeriodInMonths = 24;
fd.MaturityDate = fd.ValueDate.AddYears(2);
var maturityOnly = new EcsDepositInterestCalculator(fd, "F", false, 0, 0, null);
Check(maturityOnly.Due(fd.MaturityDate.AddDays(-1)).Count == 0 &&
    maturityOnly.Due(fd.MaturityDate).Single().Amount == 7200, "At maturity frequency");
