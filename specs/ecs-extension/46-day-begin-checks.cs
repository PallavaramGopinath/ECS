#:project ../../Infin8.Coapp.Repository/Infin8.Coapp.Repository.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// Spec 46 acceptance checks (T1-T16) over HTTP, for branches 11005 (closed day) and 1429. WRITES: passwords, day statuses, a
// voucher, Day End, a new financial year. Use a fresh disposable copy of ECS whose name ends in _test, with
// 46-day-begin-process.sql run on it, and the app running on that same copy:
//   ConnectionStrings__CSISDatabase="$ECS_CHECK_DB" dotnet run --no-launch-profile --project Infin8.Coapp.UI --urls http://localhost:5346
//   ECS_CHECK_DB="Host=localhost;Database=ecs_spec46_test;Username=…;Password=…" ECS_CHECK_URL=http://localhost:5346 \
//     dotnet run --file specs/ecs-extension/46-day-begin-checks.cs
// ECS_CHECK_PASSWORD (optional) sets the test users' password, to sign in by browser afterwards.
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ECS_CHECK_DB") ?? throw new("Set ECS_CHECK_DB."));
if (cs.Database?.EndsWith("_test") != true) throw new("Refusing: the database name must end with _test.");
var url = Environment.GetEnvironmentVariable("ECS_CHECK_URL") ?? throw new("Set ECS_CHECK_URL.");
var password = Environment.GetEnvironmentVariable("ECS_CHECK_PASSWORD") ?? "Aa1!" + Guid.NewGuid().ToString("N");
await using var db = NpgsqlDataSource.Create(cs.ConnectionString);
int failed = 0;
void Check(bool ok, string label, object? detail = null)
{
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}{(ok || detail == null ? "" : " :: " + detail)}");
}
async Task<int> Sql(string sql) { await using var c = db.CreateCommand(sql); return await c.ExecuteNonQueryAsync(); }
async Task<T> Scalar<T>(string sql) { await using var c = db.CreateCommand(sql); return (T)(await c.ExecuteScalarAsync())!; }

using (var hmac = new HMACSHA512())
{
    await using var c = db.CreateCommand("update users set password_hash=$1, password_salt=$2, must_change_password=false where brcode in ('11005','1429')");
    c.Parameters.Add(new() { Value = hmac.ComputeHash(Encoding.UTF8.GetBytes(password)) });
    c.Parameters.Add(new() { Value = hmac.Key });
    await c.ExecuteNonQueryAsync();
}
Check(await Scalar<long>("select count(*) from business_day where brcode='11005' and calendar_status='B'") == 0, "11005 starts with no open day (use a fresh copy)");

async Task<Session> Login(string user)
{
    var s = new Session(url);
    var r = await s.Send(HttpMethod.Post, "/api/Auth/login", new { Username = user, Password = password });
    if (!r.IsSuccessStatusCode) throw new($"Login {user}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    return s;
}
async Task<string> Page(Session s, string path)
{
    var r = await s.Send(HttpMethod.Get, path);
    return r.StatusCode == HttpStatusCode.Redirect ? r.Headers.Location!.ToString() : ((int)r.StatusCode).ToString();
}
async Task<JsonElement> Json(Session s, string path) => (await (await s.Send(HttpMethod.Get, path)).Content.ReadFromJsonAsync<JsonElement>());
async Task<DateTime> SessionDate(Session s) => (await Json(s, "/api/Auth/me")).GetProperty("currentDate").GetDateTime().Date;
string Target(HttpResponseMessage r) => r.Headers.TryGetValues("X-Business-Day-Redirect", out var v) ? v.First() : "";
Task<HttpResponseMessage> Stage(Session s, DateTime date, decimal user, decimal member, decimal ledger) =>
    s.Send(HttpMethod.Post, "/api/Staging/AddStaging", new
    {
        Member_Id = member, Ledger_Id = ledger, Related_Account_Id = 21, Receipt_Amount = 10, CashReceipt_Amount = 10, Cash_Or_Adjustment = 1,
        Module_Name = "LEDGER", Created_By = user, Created_Date = date, Staging_Status = "I", BrCode = "11005",
        Transaction_Type = "Member Transaction", Related_Account_Data = "{}"
    });

var last = new DateTime(2026, 10, 22);
var next = new DateTime(2026, 10, 23);
var mem = await Scalar<decimal>("select min(mem_id) from mem_master where brcode='11005' and memberstatus=1 and not memberdelete and not isaccountclosed");
var led = await Scalar<decimal>("select l.led_id from fin_ledger l where l.brcode='11005' and not l.led_delete and l.led_id not in (select cash_led_id from map_general where brcode='11005') order by l.led_id limit 1");
const decimal MakerId = 110050000003;

// --- the day is closed ---
var admin = await Login("Administrator");
var admin2 = await Login("Administrator");
var maker = await Login("Maker");
Check(await SessionDate(admin) == last, "a closed-day session carries the last closed day");
Check(await Page(admin, "/") == "/day-begin", "T1 Admin is sent to Day Begin");
Check(!(await (await admin.Send(HttpMethod.Get, "/day-begin")).Content.ReadAsStringAsync()).Contains("rail-items"), "T1 no menu");
Check(await Page(maker, "/") == "/day-closed", "T2 Maker is sent to the waiting page");
Check(!(await (await maker.Send(HttpMethod.Get, "/day-closed")).Content.ReadAsStringAsync()).Contains("rail-items"), "T2 no menu");
Check(await Page(maker, "/member-transactions") == "/day-closed", "T3 a typed address is refused");
var refused = await Stage(maker, next, MakerId, mem, led);
Check(refused.StatusCode == HttpStatusCode.Conflict && Target(refused) == "/day-closed", "T4 a direct save is refused", refused.StatusCode);
Check((await admin.Send(HttpMethod.Post, "/api/Staging/ApproveStaging", 1)).StatusCode == HttpStatusCode.Conflict, "T4 a direct approval is refused");
Check((await maker.Send(HttpMethod.Post, "/api/ecsdemand/Stop", new { })).StatusCode == HttpStatusCode.Conflict, "T4 a demand write is refused although its report reads are allowed");
Check((await maker.Send(HttpMethod.Post, "/api/ecsdemand/SalaryLists/dispatch", new { })).StatusCode == HttpStatusCode.Conflict, "T4 a salary-list dispatch is refused");
Check(await Scalar<long>("select count(*) from staging_master where brcode='11005' and staging_status='I'") == 0, "T4 nothing was saved");
Check((await maker.Send(HttpMethod.Get, "/api/BusinessDay/calendar-year/2026")).StatusCode == HttpStatusCode.Forbidden, "Maker cannot read the calendar set-up");
Check(await Page(maker, "/create-financial-year") == "/day-closed", "Maker cannot open the financial year page");

foreach (var page in new[] { "report-accounts", "report-audit", "report-member", "reports-loan", "report-termdeposit", "reports-demand", "report-gb",
    "report-staff", "reports-personal-register", "report-jewelloan", "reports-certificate", "reports-income-tax", "account-transaction-explorer", "utility-emi-schedule" })
{
    var got = await Page(maker, "/" + page);
    if (got != "200") Check(false, "T16 /" + page, got);
}
foreach (var api in new[] { "/api/Print/GetReportNameList/3/11005", "/api/ecsdemand/ReportHistory", "/api/ecsdemand/SalaryLists", "/api/loansanction/DisbursementVoucher/1", "/api/Transaction/GetAllLedgers/11005", "/api/catalogue-reports/loan-options", "/api/account-explorer/ledgers" })
{
    var got = (await maker.Send(HttpMethod.Get, api)).StatusCode;
    if (got == HttpStatusCode.Conflict) Check(false, "T16 " + api, got);
}
Check(true, "T16 report pages and their lookups are reachable while closed");

// --- Day Begin ---
var state = await Json(admin, "/api/BusinessDay/state");
Check(state.GetProperty("nextDate").GetDateTime().Date == next && state.GetProperty("lastClosed").GetDateTime().Date == last, "Day Begin offers 23-10-2026", state);
Check((await maker.Send(HttpMethod.Post, "/api/BusinessDay/day-begin", new { Date = next })).StatusCode == HttpStatusCode.Forbidden, "Maker cannot begin the day");
Check((await admin.Send(HttpMethod.Post, "/api/BusinessDay/day-begin", new { Date = next.AddDays(3) })).StatusCode == HttpStatusCode.Conflict, "another date is refused");
var both = await Task.WhenAll(new[] { admin, admin2 }.Select(s => s.Send(HttpMethod.Post, "/api/BusinessDay/day-begin", new { Date = next })));
var dates = await Task.WhenAll(both.Select(r => r.Content.ReadFromJsonAsync<DateTime>()));
Check(both.All(r => r.IsSuccessStatusCode) && dates.All(d => d.Date == next), "T9 two Admins together get the same day");
Check(await Scalar<long>("select count(*) from business_day where brcode='11005' and calendar_status='B'") == 1
    && await Scalar<long>("select count(*) from business_day_log where brcode='11005' and action='B' and calendar_date='2026-10-23' and usr_id=110050000001") == 1, "T9 one open day, logged once");
Check(await Page(maker, "/member-transactions") == "/login?dayChanged=true", "a session dated earlier must sign in again");
Check((await maker.Send(HttpMethod.Post, "/api/Auth/refresh")).StatusCode == HttpStatusCode.Conflict, "T8 a silent refresh does not take the new date");
Check((await maker.Send(HttpMethod.Post, "/api/Auth/refresh?newDay=true")).IsSuccessStatusCode && await SessionDate(maker) == next, "T6 Check again takes the new date");
Check(await Page(maker, "/") == "200" && (await (await maker.Send(HttpMethod.Get, "/")).Content.ReadAsStringAsync()).Contains("rail-items"), "T6 the menu opens");
await admin.Send(HttpMethod.Post, "/api/Auth/refresh?newDay=true");
Check(await Page(admin, "/") == "200", "T5 the Admin enters without a second login");
Check(await Page(await Login("Checker"), "/") == "200", "T13 login while the day is open");

// --- posting ---
var stale = await Stage(maker, last, MakerId, mem, led);
Check(stale.StatusCode == HttpStatusCode.BadRequest && (await stale.Content.ReadAsStringAsync()).Contains("open business day is 23-10-2026"), "R4 a line dated on the closed day is refused", await stale.Content.ReadAsStringAsync());
var good = await Stage(maker, next, MakerId, mem, led);
Check(good.IsSuccessStatusCode, "a line dated on the open day is saved", await good.Content.ReadAsStringAsync());
var staging = await Scalar<decimal>("select max(staging_id) from staging_master where brcode='11005' and staging_status='I'");
Check((await maker.Send(HttpMethod.Post, "/api/Staging/MakeStaging", staging)).IsSuccessStatusCode, "submitted");
await Sql($"update staging_master set created_date='2026-10-22' where staging_id={staging}");
var old = await admin.Send(HttpMethod.Post, "/api/Staging/ApproveStaging", staging);
Check(old.StatusCode == HttpStatusCode.BadRequest && (await old.Content.ReadAsStringAsync()).Contains("Sign in again"), "a line left from another day cannot be approved", await old.Content.ReadAsStringAsync());
await Sql($"update staging_master set created_date='2026-10-23' where staging_id={staging}");
var approved = await admin.Send(HttpMethod.Post, "/api/Staging/ApproveStaging", staging);
Check(approved.IsSuccessStatusCode, "approved on the open day", await approved.Content.ReadAsStringAsync());

// --- Day End with other users signed in ---
var me = await Json(admin, "/api/Auth/me");
var end = await admin.Send(HttpMethod.Post, "/api/BusinessDay/day-end", new { ProcessDate = next, FromDate = next, ToDate = next, BrCode = "11005", YrId = me.GetProperty("yrId").GetDecimal(), Created_By = 110050000001 });
Check(end.IsSuccessStatusCode, "Day End", await end.Content.ReadAsStringAsync());
Check(await Scalar<long>("select count(*) from business_day_log where brcode='11005' and action='E' and calendar_date='2026-10-23'") == 1, "Day End is logged");
var late = await Stage(maker, next, MakerId, mem, led);
Check(late.StatusCode == HttpStatusCode.Conflict && Target(late) == "/day-closed", "T7 a page left open cannot save after Day End");
state = await Json(admin, "/api/BusinessDay/state");
Check(state.GetProperty("holidays").GetArrayLength() == 2 && state.GetProperty("nextDate").GetDateTime().Date == new DateTime(2026, 10, 26), "T10 the holidays are skipped and listed", state);

// --- the other branch ---
var other = (await Scalar<string>("select username from users where brcode='1429' limit 1")).Trim();
var second = await Login(other);
Check(await Page(second, "/") == "200", "T12 1429 works while 11005 is closed");
await Sql("update gen_bank_name set is_onboarding_complete=false where brcode='1429'; update business_day set calendar_status='N' where brcode='1429' and calendar_status='B'");
Check(await Page(second, "/") == "/onboarding", "T14 onboarding comes first");
await Sql("update gen_bank_name set is_onboarding_complete=true, bank_type=1 where brcode='1429'");
Check(await Page(await Login(other), "/") == "200", "T15 a PCARDB branch without an open day is not gated");
await Sql("update gen_bank_name set bank_type=3 where brcode='1429'; update business_day set calendar_status='B' where brcode='1429' and calendar_date in ('2026-12-01','2026-12-02')");
Check(await Page(second, "/") == "/day-closed", "two open days stop everyone");
await Sql("update business_day set calendar_status='N' where brcode='1429' and calendar_date='2026-12-02'");

// --- 31 March ---
await Sql("update business_day set calendar_status='E' where brcode='11005' and calendar_status='N'");
admin = await Login("Administrator");
Check(await Page(admin, "/") == "/day-begin" && (await Json(admin, "/api/BusinessDay/state")).GetProperty("state").GetInt32() == 2, "T11 the Admin can sign in with no calendar left");
Check(await Page(admin, "/create-financial-year") == "200", "T11 the financial year page opens");
me = await Json(admin, "/api/Auth/me");
// What CreateNewFinancialYear.razor sends: the dates of the year being followed.
var made = await admin.Send(HttpMethod.Get, $"/api/Accounts/create-year/{me.GetProperty("yrId").GetDecimal()}/2026-04-01/2027-03-31/110050000001/11005");
state = await Json(admin, "/api/BusinessDay/state");
Check(made.IsSuccessStatusCode && state.GetProperty("nextDate").GetDateTime().Date == new DateTime(2027, 4, 1) && state.GetProperty("yearFrom").GetDateTime().Date == new DateTime(2027, 4, 1), "T11 the next year and its calendar exist", state);
Check((await admin.Send(HttpMethod.Post, "/api/BusinessDay/day-begin", new { Date = "2027-04-01" })).IsSuccessStatusCode, "T11 1 April is begun");
await admin.Send(HttpMethod.Post, "/api/Auth/refresh?newDay=true");
Check(await SessionDate(admin) == new DateTime(2027, 4, 1) && await Page(admin, "/") == "200", "T11 the Admin works in the new year");

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;

// Cookies are Secure, so they are carried by hand over http://localhost.
sealed class Session(string url)
{
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(url) };
    readonly Dictionary<string, string> cookies = new();
    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body);
        if (!path.StartsWith("/api")) request.Headers.Add("Accept", "text/html");
        if (cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}")));
        var response = await http.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var set))
            foreach (var part in set.Select(c => c.Split(';')[0].Split('=', 2)))
                if (part[1].Length > 0) cookies[part[0]] = part[1]; else cookies.Remove(part[0]);
        return response;
    }
}
