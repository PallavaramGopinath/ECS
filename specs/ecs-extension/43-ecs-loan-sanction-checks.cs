#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// Spec 43 acceptance checks for branch 1429. WRITES (sanctions, a disbursement, member changes): use a disposable copy only.
// ECS_CHECK_DB="Host=localhost;Database=ecs_spec43_test;Username=…;Password=…" dotnet run --file specs/ecs-extension/43-ecs-loan-sanction-checks.cs
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ECS_CHECK_DB") ?? throw new("Set ECS_CHECK_DB."));
if (cs.Database?.EndsWith("_test") != true) throw new("Refusing: the database name must end with _test.");
const string Br = "1429";
const long Surety = 14290000001, NoSuretyScheme = 14290000005;
int failed = 0;
void Check(bool ok, string label, string? detail = null)
{
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}{(ok || detail == null ? "" : " :: " + detail)}");
}

CSISContext Db() => new(new DbContextOptionsBuilder<CSISContext>().UseNpgsql(cs.ConnectionString).Options);
async Task<T> With<T>(Func<UnitOfWork, Task<T>> f) { await using var db = Db(); return await f(new UnitOfWork(db)); }
Task<T> San<T>(Func<EcsLoanSanctionHandler, Task<T>> f) => With(u => f(new EcsLoanSanctionHandler(u, null!, null!)));
Task<T> Ded<T>(Func<EcsSanctionDeductionsHandler, Task<T>> f) => With(u => f(new EcsSanctionDeductionsHandler(u)));
async Task Sql(string sql) { await using var db = Db(); await db.Database.ExecuteSqlRawAsync(sql); }

var info = await With(u => u.FinYearMaster.GetDayBeginInfo(Br));
var ctx = new EcsUserContextVM { BrCode = Br, UsrId = 14290000001, YrId = info.YearId, CurrentDate = info.CurrentDate.Date,
    YrBeginningDate = info.YearBeginningDate, YrEndDate = info.YearEndDate };
var day = ctx.CurrentDate;

// Borrowers: active, no ECS loan, and a free valid surety who has no loan either.
await using var pick = Db();
var active = await pick.mem_master.AsNoTracking().Where(m => m.brcode == Br && m.memberstatus == 1 && !m.memberdelete
    && !m.isaccountclosed && !m.ismemexpired && m.dob > new DateTime(1980, 1, 1)).OrderBy(m => m.mem_id).ToListAsync();
var withLoans = (await pick.Loan_Master.Where(l => l.BrCode == Br && !l.Loan_Delete && !l.IsAccountClosed).Select(l => l.Mem_Id).ToListAsync()).ToHashSet();
var used = (await With(u => u.EcsLoanSanction.GetSuretyUsesAsync(0, Br))).Select(x => x.SuretyId).ToHashSet();
var free = active.Where(m => !withLoans.Contains(m.mem_id) && !used.Contains(m.mem_id)).ToList();
Console.WriteLine($"{free.Count} free members; day {day:dd-MM-yyyy}");
var (a, b, s, c, t) = (free[0], free[1], free[2], free[3], free[4]);
await Sql($"update mem_master set suretymem_id=0 where brcode='{Br}' and suretymem_id in ({s.mem_id},{t.mem_id},{a.mem_id},{b.mem_id},{c.mem_id})");
await Sql($"update mem_master set suretymem_id={s.mem_id} where mem_id in ({a.mem_id},{b.mem_id})");
await Sql($"update mem_master set suretymem_id={a.mem_id} where mem_id={s.mem_id}");
await Sql($"update mem_master set suretymem_id=14290000000 where mem_id={c.mem_id}");

async Task<(SanctionSaveResultVM Result, SuretyLoanSanctionSaveVM Vm)> Save(decimal mem, long scheme, double amount = 60000,
    Func<EcsRecoverablesVM, decimal, List<DeductableLoanRowVM>>? extra = null, Action<SuretyLoanSanctionSaveVM>? tweak = null,
    List<EcsShareCapitalRecoveryChoiceVM>? choices = null)
{
    var m = await With(u => u.EcsLoanSanction.GetMemberByIdAsync(mem, day, Br));
    var d = await San(h => h.GetSchemeDefaultsAsync(scheme, mem, 0, day, Br));
    var req = new EcsRecoverablesRequestVM { MemId = mem, SuretyMemId = m.SuretyMem_Id, SchemeId = scheme, LoanAmount = amount,
        PeriodOfLoan = 20, Roi = d.RateOfInterest, FirstDueDate = d.FirstDueDate, ShareCapitalChoices = choices ?? new() };
    var r = await San(h => h.GetRecoverablesAsync(req, day, Br));
    var vm = new SuretyLoanSanctionSaveVM { Mem_Id = mem, SuretyMem_Id = m.SuretyMem_Id, Scheme_Id = scheme, LoanAmount = amount, PeriodOfLoan = 20,
        RateOfInterest = d.RateOfInterest, PenalRate = d.PenalRate, InstalmentAmount = r.InstalmentAmount, FirstDueDate = d.FirstDueDate,
        GrossPay = 200000, OverrideStipulatedPeriod = true, DeductionRows = r.Recoverables, ShareCapitalChoices = choices ?? new(),
        ShareCapitalFingerprint = r.ShareCapitalCalculation?.InputFingerprint };
    if (extra != null) vm.DeductionRows.AddRange(extra(r, m.SuretyMem_Id));
    tweak?.Invoke(vm);
    return (await San(h => h.SaveAsync(vm, ctx)), vm);
}

// --- 4. deductions setup ---
var setup = await Ded(h => h.GetSetupAsync(Br));
Check(setup.Deductions.Count(d => d.LedgerId == 14290000024) == 2, "share capital listed for member and surety");
Check(!setup.Ledgers.Any(l => l.Value is "14290000006" or "14290000177") && setup.Ledgers.Count > 100, "loan ledgers not selectable");
var thrift = new EcsSanctionDeductionVM { LedgerId = 14290000026, DeductFrom = "S" };
var fee = new EcsSanctionDeductionVM { LedgerId = 14290000061, DeductFrom = "S" };
foreach (var x in new[] { thrift, fee })
    if (!setup.Deductions.Any(d => d.LedgerId == x.LedgerId && d.DeductFrom == "S")) Check((await Ded(h => h.SaveAsync(x, ctx))).Success, "add surety deduction " + x.LedgerId);
Check((await Ded(h => h.SaveAsync(thrift, ctx))) is { Success: false } dup && dup.Message!.Contains("already"), "duplicate pair refused");
Check(!(await Ded(h => h.SaveAsync(new() { LedgerId = 14290000006 }, ctx))).Success, "loan ledger refused by server");
Check(!(await Ded(h => h.SaveAsync(new() { LedgerId = 110050000061 }, ctx))).Success, "another branch's ledger refused");
var list = await Ded(h => h.GetActiveAsync(Br));
decimal Id(decimal led, string from) => list.First(d => d.LedgerId == led && d.DeductFrom == from).Id;
var books = list.First(d => d.LedgerId == 14290000062);
books.IsActive = false;
await Ded(h => h.SaveAsync(books, ctx));
Check((await Ded(h => h.GetActiveAsync(Br))).All(d => d.Id != books.Id) && await San(h => h.ResolveDeductionAsync(books.Id, Br)) == null, "inactive deduction disappears");
Check((await Ded(h => h.SaveAsync(new() { LedgerId = books.LedgerId, DeductFrom = "M" }, ctx))).Message!.Contains("inactive"), "re-adding an inactive pair is explained");
books.IsActive = true;
await Ded(h => h.SaveAsync(books, ctx));

// --- 1. dormant ---
await Sql($"update mem_master set memberstatus=2 where mem_id={a.mem_id}");
var dm = await San(h => h.GetMemberAsync(a.memberno!, day, Br));
Check(!dm.Found && dm.Message!.Contains("dormant"), "dormant member by number refused", dm.Message);
Check(!(await San(h => h.GetSelectedMemberAsync(a.mem_id, day, Br))).Found, "dormant member from search refused");
Check((await San(h => h.SearchMembersAsync(a.memberno!, Br))).Any(m => m.MemId == a.mem_id), "dormant member still listed in search");
Check((await Save(a.mem_id, Surety)).Result is { Success: false } r1 && r1.Message!.Contains("dormant"), "dormant refused on save");
await Sql($"update mem_master set memberstatus=1 where mem_id={a.mem_id}");
var old = await pick.Loan_Sanction.AsNoTracking().Where(x => x.BrCode == Br && !x.LoanSanction_Delete
    && pick.mem_master.Any(m => m.mem_id == x.Mem_Id && m.memberstatus == 2)).OrderByDescending(x => x.LoanSanction_Id).FirstAsync();
Check((await San(h => h.GetAsync(old.LoanSanction_Id, Br)))?.Member.Found == true, "old sanction of a dormant member opens");

// --- 2. rates ---
Check((await Save(a.mem_id, Surety, tweak: v => v.RateOfInterest = 5)).Result.Message!.Contains("interest rate has changed"), "tampered interest rate refused");
Check((await Save(a.mem_id, Surety, tweak: v => v.PenalRate = 0)).Result.Message!.Contains("interest rate has changed"), "tampered penal rate refused");
Check((await San(h => h.GetSchemeDefaultsAsync(110050000001, 0, 0, day, "11005"))).Warnings.Any(w => w.Code == "ROI_NOT_FOUND" && w.Blocking), "scheme without rates blocked");

// --- 3. surety ---
var (ra, va) = await Save(a.mem_id, Surety);
Check(ra.Success, "A sanctioned with surety S", ra.Message);
var db1 = await San(h => h.GetSchemeDefaultsAsync(Surety, b.mem_id, 0, day, Br));
Check(db1.SuretyInUseMessage?.Contains(a.memberno!) == true, "B is told S stands for A", db1.SuretyInUseMessage);
Console.WriteLine("     " + db1.SuretyInUseMessage);
Check((await Save(b.mem_id, Surety)).Result is { Success: false } r2 && r2.Message!.Contains("already stands surety"), "B refused on save");
Check((await San(h => h.GetSchemeDefaultsAsync(NoSuretyScheme, b.mem_id, 0, day, Br))).SuretyInUseMessage == null, "scheme without surety not checked");
Check((await San(h => h.GetSchemeDefaultsAsync(Surety, a.mem_id, 0, day, Br))).SuretyInUseMessage == null, "A may use S again");
Check((await San(h => h.GetSchemeDefaultsAsync(Surety, s.mem_id, 0, day, Br))).SuretyInUseMessage == null, "A and S may stand for each other");
Check((await San(h => h.SearchMembersAsync(s.memberno!, Br, b.mem_id))).All(m => m.MemId != s.mem_id), "S not offered to B");
Check((await San(h => h.AssignSuretyAsync(a.mem_id, t.mem_id, day, Br))).SuretyMem_Id == s.mem_id, "a free, valid surety is not replaced");
Check((await San(h => h.AssignSuretyAsync(b.mem_id, s.mem_id, day, Br))).Message != null, "S refused as B's new surety");
var nb = await San(h => h.AssignSuretyAsync(b.mem_id, t.mem_id, day, Br));
Check(nb.Message == null && nb.SuretyMem_Id == t.mem_id, "B's surety changed to T", nb.Message);
Check((await San(h => h.GetSelectedMemberAsync(c.mem_id, day, Br))).SuretyMem_Id == 0, "blank surety record means no surety");
Check((await San(h => h.AssignSuretyAsync(c.mem_id, t.mem_id, day, Br))).Message != null, "surety registered to another active member refused");
await Sql($"update mem_master set suretymem_id=110050000000 where mem_id=(select min(mem_id) from mem_master where brcode='11005' and memberstatus=1 and not isaccountclosed)");
var mrf = await pick.mem_master.Where(m => m.brcode == "11005" && m.memberstatus == 1 && !m.isaccountclosed).MinAsync(m => m.mem_id);
Check((await San(h => h.GetSelectedMemberAsync(mrf, day, "11005"))).SuretyMem_Id == 0, "blank mem_master row in 11005 is not a surety");
// both clerks want the same free surety at once
var x1 = free[5]; var x2 = free[6]; var y = free[7];
await Sql($"update mem_master set suretymem_id=0 where brcode='{Br}' and (mem_id in ({x1.mem_id},{x2.mem_id}) or suretymem_id={y.mem_id})");
var race = await Task.WhenAll(San(h => h.AssignSuretyAsync(x1.mem_id, y.mem_id, day, Br)), San(h => h.AssignSuretyAsync(x2.mem_id, y.mem_id, day, Br)));
Check(race.Count(r => r.SuretyMem_Id == y.mem_id) == 1, "simultaneous assignment gives the surety to one member");

await San(h => h.DeleteAsync(ra.LoanSanction_Id, ctx));
await Sql($"update mem_master set suretymem_id={s.mem_id} where mem_id={b.mem_id}");
Check((await San(h => h.GetSchemeDefaultsAsync(Surety, b.mem_id, 0, day, Br))).SuretyInUseMessage == null, "S free after A's sanction is deleted");
await Sql($"update mem_master set suretymem_id={t.mem_id} where mem_id={b.mem_id}");

// --- 4. manual rows and posting ---
DeductableLoanRowVM Manual(decimal id, double amt) => new() { IsManual = true, Deduction_Id = id, Outstanding = amt, Ledger_Name = "x", Status = "G" };
Check((await Save(a.mem_id, Surety, extra: (_, _) => [Manual(0, 10)])).Result.Message!.Contains("not an active sanction deduction"), "manual row without a deduction refused");
var em = await Save(a.mem_id, NoSuretyScheme, 20000, extra: (_, _) => [Manual(Id(14290000061, "S"), 10)]);
Check(em.Result.Message!.Contains("no surety"), "surety row refused on a loan without surety", em.Result.Message);
var (rp, _) = await Save(a.mem_id, Surety, extra: (_, _) => [Manual(Id(14290000061, "M"), 11), Manual(Id(14290000061, "S"), 12), Manual(Id(14290000026, "S"), 13)],
    choices: [new() { Status = "MS", Amount = 500 }, new() { Status = "SS", Amount = 700 }]);
Check(rp.Success, "sanction with member and surety deductions", rp.Message);
var note = await With(u => u.EcsLoanSanction.GetOfficeNoteAsync(rp.LoanSanction_Id, Br));
Check(note.Any(n => n.ReceiptDescription == "ENTRANCE FEES (Surety)"), "Office Note marks the surety line");
var elig = await pick.Loan_Eligibility.AsNoTracking().FirstAsync(e => e.LoanElig_Id == rp.LoanElig_Id);
Check(elig.OtherDues == 11 + 12 + 13 && elig.ShareCapitalSurityDue == 700, "eligibility splits member and surety dues", $"{elig.OtherDues}");
var bank = (await With(u => u.EcsLoanDisbursement.GetBankLedgersAsync(Br))).First();
var pay = await With(u => new EcsLoanDisbursementHandler(u).DisburseAsync(new() { SanctionIds = [rp.LoanSanction_Id], Mode = "C",
    BankLedId = bank.LedId, InstrumentNo = "SPEC43", InstrumentDate = day }, ctx));
Check(pay.Success, "disbursed", string.Join(" | ", pay.Reasons.Append(pay.Message)));
var mt = await pick.Mem_Trn.AsNoTracking().Where(x => x.Voc_Id == pay.VocId && x.BrCode == Br).ToListAsync();
Check(mt.Count == 2 && mt.Any(x => x.Mem_Id == a.mem_id && x.Rpt_Amt == 500) && mt.Any(x => x.Mem_Id == s.mem_id && x.Rpt_Amt == 700),
    "mem_trn: share capital to member and to surety; none for entrance fees");
var dt = await pick.Deposit_Trn.AsNoTracking().Where(x => x.Voc_Id == pay.VocId && x.BrCode == Br).ToListAsync();
Check(dt.Count == 1 && dt[0].Mem_Id == s.mem_id && dt[0].Receipt_Amount == 13, "deposit_trn: surety's thrift deposit");
var vt = await pick.Fin_Voucher_Trn.AsNoTracking().Where(x => x.Voc_Id == pay.VocId && x.BrCode == Br).ToListAsync();
Check(vt.Any(x => x.Led_Id == 14290000061 && x.Mem_Id == a.mem_id && x.Voc_Rpt == 11) && vt.Any(x => x.Led_Id == 14290000061 && x.Mem_Id == s.mem_id && x.Voc_Rpt == 12),
    "voucher: entrance fees carry the right member");
Check(vt.Count > 0 && Math.Abs(vt.Sum(x => x.Voc_Rpt) - vt.Sum(x => x.Voc_Pmt)) < 0.005, "voucher balances");
await Sql($"update mem_master set suretymem_id={s.mem_id} where mem_id={b.mem_id}");
Check((await San(h => h.GetSchemeDefaultsAsync(Surety, b.mem_id, 0, day, Br))).SuretyInUseMessage?.Contains("(loan ") == true, "S in use through the live loan after disbursement");
await Sql($"update mem_master set suretymem_id={t.mem_id} where mem_id={b.mem_id}");

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
