#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// Spec 45 acceptance checks for branches 11005 and 1429. WRITES (vouchers, a cancellation, Day End): use a disposable copy only.
// ECS_CHECK_DB="Host=localhost;Database=ecs_spec45_test;Username=…;Password=…" dotnet run --file specs/ecs-extension/45-member-transaction-checks.cs
using System.Text.Json;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ECS_CHECK_DB") ?? throw new("Set ECS_CHECK_DB."));
if (cs.Database?.EndsWith("_test") != true) throw new("Refusing: the database name must end with _test.");
var Br = "11005";
var BankLedger = 110050000002m;
int failed = 0;
void Check(bool ok, string label, object? detail = null)
{
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}{(ok || detail == null ? "" : " :: " + detail)}");
}

// The narration rule itself.
var who = new MemberVoucherNarration("12", "34", "R KUMAR");
Check(who.Format("Loan No: 12", null) == "Mem No 12, Per.No 34, R KUMAR, Loan No: 12" && who.Format("Loan No: 12", " ") == who.Format("Loan No: 12"), "blank keeps the default");
Check(who.Format("Loan No: 12", "Part, Loan No: 123") == "Part, Loan No: 123, Loan No: 12", "a longer number is not a mention");
Check(who.Format("Loan No: 12", "loan no: 12 part") == "loan no: 12 part", "a mentioned reference is not repeated");
var full = who.Format("Loan No: 12", new string('Z', 100));
Check(full.Length == 100 && full.EndsWith("Z, Loan No: 12"), "a 100-character text gives way to the reference", full);

var services = new ServiceCollection();
services.AddDbContext<CSISContext>(o => o.UseNpgsql(cs.ConnectionString));
services.AddScoped<DbContext>(p => p.GetRequiredService<CSISContext>());
services.AddScoped<IUnitOfWork, UnitOfWork>();
foreach (var type in typeof(TransactionsHandler).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && t.Name.EndsWith("Handler")))
{
    services.AddScoped(type);
    if (type.GetInterface("I" + type.Name) is { } contract) services.AddScoped(contract, type);
}
await using var provider = services.BuildServiceProvider();
async Task<T> With<H, T>(Func<H, Task<T>> call) where H : notnull
{
    await using var scope = provider.CreateAsyncScope();
    return await call(scope.ServiceProvider.GetRequiredService<H>());
}
Task<T> Db<T>(Func<CSISContext, Task<T>> call) => With(call);

// A closed branch gives the last closed day (spec 46), so begin the next one first.
async Task OpenDay()
{
    var state = await With((ICalendarHandler h) => h.GetDayStateAsync(Br));
    if (state.State == DayState.Closed) await With((ICalendarHandler h) => h.DayBeginProcess(Br, state.NextDate!.Value, 110050000001));
}
await OpenDay();
var info = await With((IUnitOfWork u) => u.FinYearMaster.GetDayBeginInfo(Br));
var day = info.CurrentDate.Date;
var maker = new UserInfoDto { BrCode = Br, UserId = 110050000003, YrId = info.YearId, CurrentDate = day };
maker.Roles.Add("Maker");
const decimal Checker = 110050000002;

Task<bool> Stage(decimal mem, int acc, decimal ledger, double receipt, double payment, int cash, object data, string? bank = null, string? cheque = null, string? narration = null) =>
    With((IStagingDetailsHandler h) => h.AddStagingDetails(new DtoStaging_Details
    {
        Member_Id = mem, Related_Account_Id = acc, Ledger_Id = ledger, Receipt_Amount = receipt, Payment_Amount = payment, Module_Name = "check",
        Cash_Or_Adjustment = cash, Related_Account_Data = JsonSerializer.Serialize(data), Created_By = maker.UserId, Created_Date = day,
        Staging_Status = "I", BrCode = Br, Cheque_No = cheque, Cheque_Date = cheque == null ? null : day, Issue_Bank_Name = bank,
        CashReceipt_Amount = cash == 1 ? receipt : 0, AdjustmentReceipt_Amount = cash == 2 ? receipt : 0,
        CashPayment_Amount = cash == 1 ? payment : 0, AdjustmentPayment_Amount = cash == 2 ? payment : 0, Transaction_Type = "Member Transaction",
        Narration = narration
    }, maker));
Task<List<AccountTransactionVM>> Lines(decimal mem) => With((IStagingDetailsHandler h) => h.GetAccountTransactions(day, mem, "I", Br));
Task<bool> Narrate(AccountTransactionVM line, string text) => With(async (IStagingDetailsHandler h) =>
{
    await h.SaveNarrationAsync(new StagingNarrationVM { Staging_Id = line.Staging_Id, Detail_Id = line.Detail_Id, Narration = text }, maker);
    return true;
});
async Task<List<Infin8.Coapp.Models.Fin_Voucher_Trn>> Approve(decimal staging)
{
    Check(await With((IStagingDetailsHandler h) => h.MakeStagingDetails(staging, Br)), "submitted");
    var voucher = await With((ITransactionsHandler h) => h.SaveTransaction(staging, "MTRN", Checker, info.YearId, Br));
    Check(voucher.Voc_Id > 0, "approved", voucher.Message);
    return await Db(db => db.Fin_Voucher_Trn.AsNoTracking().Where(t => t.Voc_Id == voucher.Voc_Id).OrderBy(t => t.Voc_Trn_Id).ToListAsync());
}

var tooLong = false;
try { await Stage(1, 21, 1, 1, 0, 1, new { }, narration: new string('x', 101)); } catch (EcsRecoveryException) { tooLong = true; }
Check(tooLong, "a narration over 100 characters is refused at Initiate");

// 1. A recovery over two loans: the Maker's text on every line, each with its own loan number.
var twoLoans = await Db(db => (from l in db.Loan_Master join m in db.mem_master on l.Mem_Id equals m.mem_id
    where l.BrCode == Br && m.brcode == Br && l.Loan_Type == 1 && !l.IsAccountClosed && !l.Loan_Delete && !m.isaccountclosed && !m.memberdelete && m.memberstatus == 1
    group l by l.Mem_Id into g where g.Count() == 2 orderby g.Key select g.Key).Take(30).ToListAsync());
var recovered = false;
foreach (var mem in twoLoans)
{
    var preview = await With((IEcsLoanRecoveryHandler h) => h.GetRecoveryLoansAsync(mem,
        new EcsUserContextVM { BrCode = Br, UsrId = maker.UserId, YrId = info.YearId, CurrentDate = day }));
    var loans = EcsRecoveryAppropriator.Order(preview.Loans.Where(l => !l.IsPending)).ToList();
    var amount = Math.Floor(EcsRecoveryAppropriator.TotalToClose(loans)) - 1;
    if (loans.Count != 2 || EcsRecoveryAppropriator.Validate(loans, amount) != null) continue;
    var split = EcsRecoveryAppropriator.Appropriate(loans, amount).ToDictionary(a => a.Loan_Id);
    if (split.Values.Any(a => a.PrlColl + a.IntColl + a.PIColl <= 0)) continue;
    await Stage(mem, 58, 0, amount, 0, 1, new DtoEcsLoanRecovery
    {
        MemId = mem, ApplicationDate = preview.ApplicationDate, RecoveryAmount = amount, CashOrAdjustment = 1,
        Lines = loans.Select(l => new DtoEcsLoanRecoveryLine
        {
            Loan_Id = l.Loan_Id, Loan_No = l.Loan_No, IntNow = l.IntNow, IntCalcDate = preview.ApplicationDate,
            PINow = l.PI_Application is 2 or 3 ? l.PINow : 0, PICalcDate = l.PI_Application is 2 or 3 ? preview.ApplicationDate : null,
            PIColl = split[l.Loan_Id].PIColl, IntColl = split[l.Loan_Id].IntColl, PrlColl = split[l.Loan_Id].PrlColl,
            Soc_Roi = l.CurrentRoi, SocPI_Rate = l.CurrentPi, ClosesLoan = split[l.Loan_Id].ClosesLoan
        }).ToList()
    }, narration: " Part recovery of\n loans by cash ");
    var line = (await Lines(mem)).Single();
    Check(line.Line_Narration == "Part recovery of loans by cash", "the narration entered before Initiate is staged", line.Line_Narration);
    var posted = await Approve(line.Staging_Id);
    foreach (var p in posted) Console.WriteLine($"     {p.Led_Id} {p.Voc_Rpt} {p.Voc_Narr}");
    Check(loans.All(l => posted.Any(p => p.Voc_Narr!.StartsWith("Part recovery of loans by cash, ") && p.Voc_Narr.EndsWith(l.Loan_No!.Trim()))), "each loan's lines carry the text and its own number");
    Check(posted.Single(p => p.Status == "C").Voc_Narr == line.Default_Narration, "the cash line keeps the default");
    recovered = true;
    break;
}
Check(recovered, "found a member with two recoverable loans");

// 2. A new RD: the number is allotted at approval and still reaches an edited narration.
var opened = false;
foreach (var mem in twoLoans.AsEnumerable().Reverse())
{
    var setup = await With((IEcsRdCreateHandler h) => h.GetSetupAsync(mem, Br, day));
    if (setup.Message != null || setup.FirstHolder == null || setup.Schemes.Count == 0) continue;
    var calc = await With((IEcsRdCreateHandler h) => h.CalculateAsync(new DtoEcsRdCreate
    {
        MemId = mem, MemberNo = setup.FirstHolder.MemberNo, MemberName = setup.FirstHolder.MemberName, ApplicationDate = day, ValueDate = day,
        CashOrAdjustment = 1, TDScheme_Id = setup.Schemes[0].TDScheme_Id, TDScheme_Name = setup.Schemes[0].TDScheme_Name, Instalment = 500,
        PeriodInMonths = 12, NameOnBond = setup.FirstHolder.MemberName, Holders = [setup.FirstHolder],
        Nominee1Name = "NOMINEE", Nominee1Age = 30, Nominee1Relationship = "Spouse"
    }, Br, day));
    if (calc.Message != null) { Console.WriteLine("     " + calc.Message); continue; }
    await Stage(mem, 17, 0, 500, 0, 1, calc.Dto);
    var line = (await Lines(mem)).Single();
    await Narrate(line, "First instalment");
    var posted = await Approve(line.Staging_Id);
    var narration = posted.FirstOrDefault(p => p.Status != "C")?.Voc_Narr;
    Check(narration?.StartsWith("First instalment, ") == true && narration.Any(char.IsDigit), "the allotted RD number is added", narration);
    Console.WriteLine("     " + narration);
    opened = true;
    break;
}
Check(opened, "opened an RD");

// 3. A member cancellation with an added bank receipt, in branch 1429: 11005 lacks the family welfare set-up a cancellation needs.
var (mainBranch, mainDay, mainUser) = (Br, day, maker);
Br = "1429";
await OpenDay();
info = await With((IUnitOfWork u) => u.FinYearMaster.GetDayBeginInfo(Br));
BankLedger = 14290000156; day = info.CurrentDate.Date;
maker = new UserInfoDto { BrCode = Br, UserId = 14290000001, YrId = info.YearId, CurrentDate = day };
maker.Roles.Add("Admin");
var candidates = await Db(db => db.mem_master.Where(m => m.brcode == Br && m.memberstatus == 1 && !m.isaccountclosed && !m.memberdelete && !m.ismemexpired)
    .OrderByDescending(m => m.mem_id).Select(m => m.mem_id).Take(150).ToListAsync());
var cancelled = false;
var why = new List<string>();
foreach (var mem in candidates)
{
    var view = await With((MemberDepositPaymentHandler h) => h.PreviewAsync(mem, Br));
    if (view.Blockers.Count > 0 || view.Net <= 0)
    {
        why.Add(view.Blockers.FirstOrDefault() ?? "nothing payable");
        continue;
    }
    var staging = await With((MemberDepositPaymentHandler h) => h.StageAsync(mem,
        new MemberDepositPaymentRequest(view.Revision, MemberDepositPaymentVM.AdjustmentMode, 0, null, null), Br, maker.UserId));
    await Stage(mem, 11, BankLedger, (double)view.Net, 0, 2, new DtoOtherRelatedData { Member_Id = mem }, "TAMPERED", "990011", "Entered before adding");
    var lines = await Lines(mem);
    var bank = lines.Single(l => l.AccountId == 11);
    Check(bank.Line_Narration == "Entered before adding", "cancellation: the narration entered before Add Account is staged", bank.Line_Narration);
    var ledger = (await With((ITransactionsHandler h) => h.GetBankLedgerItems(Br))).Single(l => l.Value == BankLedger.ToString()).Text!.Trim();
    Check(bank.IssueBankName == ledger, "cancellation: the bank receipt holds the society's bank", bank.IssueBankName);
    Check(lines.Single(l => l.AccountId == 27).Default_Narration == null, "cancellation: the settlement line has no single narration");
    var refused = false;
    try { await Narrate(lines.Single(l => l.AccountId == 27), "x"); } catch (EcsRecoveryException) { refused = true; }
    Check(refused, "cancellation: the settlement line cannot be changed");
    await Narrate(bank, "Final settlement by cheque");
    await With((MemberDepositPaymentHandler h) => h.MoveAsync(staging, Br, maker.UserId, true, "I", "M"));
    var voucher = await With((MemberDepositPaymentHandler h) => h.ApproveAsync(staging, Br, maker.UserId, true));
    var posted = await Db(db => db.Fin_Voucher_Trn.AsNoTracking().Where(t => t.Voc_Id == voucher.Voc_Id && t.Led_Id == BankLedger).ToListAsync());
    Check(posted.Any(p => p.Voc_Narr == "Final settlement by cheque, 990011"), "cancellation: narration posted", string.Join("|", posted.Select(p => p.Voc_Narr)));
    Check(await Db(db => db.Fin_Voucher_Bank.AnyAsync(b => b.Voc_Id == voucher.Voc_Id && b.Fvb_Bank_Name == ledger)), "cancellation: bank name posted");
    cancelled = true;
    break;
}
Check(cancelled, "found a member who can be cancelled", string.Join("; ", why.GroupBy(w => w).Select(g => $"{g.Count()} x {g.Key}")));

(Br, day, maker) = (mainBranch, mainDay, mainUser);
info = await With((IUnitOfWork u) => u.FinYearMaster.GetDayBeginInfo(Br));

// 4. Day End archives the narration.
var edited = await Db(db => db.Staging_Details.CountAsync(d => d.BrCode == Br && d.Narration != null));
var process = new DtoDayProcess { ProcessDate = day, FromDate = day, ToDate = day, BrCode = Br, Created_By = 110050000001, YrId = info.YearId };
var before = await Db(db => db.Staging_History.CountAsync(h => h.BrCode == Br && h.Narration != null));
Check(await With((ICalendarHandler h) => h.DayEndProcess(process)), "Day End", process.Message);
Check(edited > 0 && await Db(db => db.Staging_History.CountAsync(h => h.BrCode == Br && h.Narration != null)) == before + edited, $"{edited} edited narrations archived");
Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
