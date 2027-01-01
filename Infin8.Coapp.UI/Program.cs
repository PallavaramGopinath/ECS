using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.BusinessLogic.Concrete;
using Infin8.Coapp.BusinessLogic.Interface;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.ReportServices.Concrete;
using Infin8.Coapp.ReportServices.Interface;
using Infin8.Coapp.Repository;
//using Infin8.Coapp.Repository.Concrete;
using Infin8.Coapp.Repository.Entities;
//using Infin8.Coapp.Repository.Interface;
using Infin8.Coapp.UI.Client.Pages;
using Infin8.Coapp.UI.Client.Providers;
using Infin8.Coapp.UI.Components;
using Infin8.Coapp.UI.Authentication;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Security.Claims;
var builder = WebApplication.CreateBuilder(args);

/// server client time out end
StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();
builder.Services.AddControllers();
builder.Services.AddScoped<Infin8.Coapp.Reporting.ReportOutput>();
builder.Services.AddScoped<CatalogueReportHandler>();

builder.Services.AddAntiforgery();


// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen();

var jwtSettings = builder.Configuration.GetSection("Jwt");

// Ensure we don't pass a possibly-null string to Uri. Read issuer once and validate when not in Development.
var issuer = jwtSettings["Issuer"];
var baseAddressString = builder.Environment.IsDevelopment()
    ? "https://localhost:7073/"
    : issuer ?? throw new InvalidOperationException("Configuration value 'Jwt:Issuer' is missing or null.");

builder.Services.AddScoped(sp => new HttpClient(new HttpClientHandler())
{
    BaseAddress = new Uri(baseAddressString)
});

builder.Services.AddScoped(typeof(DbContext), typeof(CSISContext));

//builder.Services.AddDbContext<CSISContext>(options =>
//    options.UseSqlServer(builder.Configuration.GetConnectionString("CSISDatabase")));

builder.Services.AddDbContext<CSISContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("CSISDatabase")

    ));

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowBlazor", builder =>
    {
        builder.WithOrigins(jwtSettings["Issuer"])
               .AllowAnyMethod()
               .AllowAnyHeader()
               .AllowCredentials();
    });
});


// JWT
builder.Services
    .AddAuthentication("CookiesJwt")
    .AddJwtBearer("CookiesJwt", options =>
    {
        //options.Audience = "";
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidAudience = jwtSettings["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(jwtSettings["Key"]!)),
        };

        // Read token from cookie
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                context.Token = context.Request.Cookies["auth-token"];
                return Task.CompletedTask;
            },
            OnChallenge = context =>
            {
                // Static SSR authorization runs before the Blazor router can show its login redirect.
                // API clients must continue to receive 401 so token refresh can work as before.
                if (BrowserAuthentication.IsPageNavigation(context.Request))
                {
                    context.HandleResponse();
                    BrowserAuthentication.RedirectToLogin(context.HttpContext);
                }
                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
builder.Services.AddHttpContextAccessor();

#region State Services
builder.Services.AddSingleton<TransactionStateService>();
builder.Services.AddSingleton<AppState>();
#endregion 

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<ISupportTicketHandler, SupportTicketHandler>();
builder.Services.AddHostedService<Infin8.Coapp.UI.Services.SupportTicketAutoCloseService>();
builder.Services.AddScoped<IDashboardMemberHandler, DashboardMemberHandler>();
builder.Services.AddScoped<IGeneralHandler, GeneralHandler>();
builder.Services.AddScoped<IAuthenticationHandler, JwtAuthenticationHandler>();

#region Mapping
builder.Services.AddScoped<IMapGeneralHandler, MapGeneralHandler>();
builder.Services.AddScoped<IMapSuspenseAccountsHandler, MapSuspenseAccountsHandler>();
builder.Services.AddScoped<IMapBanksHandler, MapBanksHandler>();
#endregion 

#region Payable
builder.Services.AddScoped<IMemPayableMasterHandler, MemPayableMasterHandler>();
builder.Services.AddScoped<IMemPayableHandler, MemPayableHandler>();
builder.Services.AddScoped<IMemPayableNotNEFTHandler, MemPayableNotNEFTHandler>();
#endregion 

#region accounts
builder.Services.AddScoped<IAccountsHandler, AccountsHandler>();
builder.Services.AddScoped<IFinVoucherTrnHandler, FinVoucherTrnHandler>();
#endregion 

#region Fin Ledger
builder.Services.AddScoped<IFinLedgerHandler, FinLedgerHandler>();
builder.Services.AddScoped<IFinLedgerFnlHandler, FinLedgerFnlHandler>();
builder.Services.AddScoped<IFinLedgerGroupHandler , FinLedgerGroupHandler>();
builder.Services.AddScoped<IFinLedgerTrnHandler, FinLedgerTrnHandler>();
#endregion 

#region Loan
builder.Services.AddScoped<ILoanSchemeHandler, LoanSchemeHandler>();
builder.Services.AddScoped<ILoanSchemeGroupHandler, LoanSchemeGroupHandler>();
builder.Services.AddScoped<ILoanMasterHandler, LoanMasterHandler>();
builder.Services.AddScoped<ILoanTrnHandler, LoanTrnHandler>();
builder.Services.AddScoped<ILoanDisburementHandler, LoanDisburementHandler>();
builder.Services.AddScoped<ILoanInstalmentHandler, LoanInstalmentHandler>();
builder.Services.AddScoped<ILoanROIHandler, LoanROIHandler>();
builder.Services.AddScoped<ILoanROITemplateHandler, LoanROITemplateHandler>();
builder.Services.AddScoped<ILoanMemberHandler, LoanMemberHandler>();
builder.Services.AddScoped<IEcsShareCapitalSetupHandler, EcsShareCapitalSetupHandler>();
builder.Services.AddScoped<IEcsSanctionDeductionsHandler, EcsSanctionDeductionsHandler>();
builder.Services.AddScoped<IEcsLoanSanctionHandler, EcsLoanSanctionHandler>();
builder.Services.AddScoped<IEcsLoanDisbursementHandler, EcsLoanDisbursementHandler>();
builder.Services.AddScoped<IEcsLoanRecoveryHandler, EcsLoanRecoveryHandler>();
builder.Services.AddScoped<IEcsRdReceiptHandler, EcsRdReceiptHandler>();
builder.Services.AddScoped<IEcsRdRefundHandler, EcsRdRefundHandler>();
builder.Services.AddScoped<MemberDepositPaymentHandler>();
builder.Services.AddScoped<IEcsRdCreateHandler, EcsRdCreateHandler>();
builder.Services.AddScoped<IEcsRdLoanHandler, EcsRdLoanHandler>();
builder.Services.AddScoped<ISocietyDashboardHandler, SocietyDashboardHandler>();
builder.Services.AddScoped<IEcsRdLoanReceiptHandler, EcsRdLoanReceiptHandler>();
builder.Services.AddScoped<EcsDepositInterestHandler>();
builder.Services.AddScoped<EcsDailyLoanInterestHandler>();
builder.Services.AddScoped<IEcsDemandHandler, EcsDemandHandler>();
builder.Services.AddScoped<IEcsRecoveryHandler, EcsRecoveryHandler>();
builder.Services.AddScoped<IOnboardingHandler, OnboardingHandler>();
builder.Services.AddScoped<ILoanEligibilityHandler, LoanEligibilityHandler>();
builder.Services.AddScoped<IJLDetailsHandler, JLDetailsHandler>();
builder.Services.AddScoped<IJLOrnmentHandler, JLOrnmentHandler>();
builder.Services.AddScoped<IJLEligibleHandler, JLEligibleHandler>();
builder.Services.AddScoped<IJLMaximimumLimitHandler, JLMaximimumLimitHandler>();
builder.Services.AddScoped<IJLDailyMarketRateHandler, JLDailyMarketRateHandler>();
builder.Services.AddScoped<ILienHandler, LienHandler>();
builder.Services.AddScoped<ILienTrnHandler, LienTrnHandler>();
#endregion 

#region Member
builder.Services.AddScoped<ICRMHandler, CRMHandler>();

builder.Services.AddScoped<IMemTrnHandler, MemTrnHandler>();
#endregion 

#region Employee
builder.Services.AddScoped<IEmpMasterHandler, EmpMasterHandler>();
#endregion 

#region Reference
builder.Services.AddScoped<IReferenceHandler, ReferenceHandler>();
builder.Services.AddScoped<IAreaMasterHandler, AreaMasterHandler>();
builder.Services.AddScoped<IBankMasterHandler, BankMasterHandler>();
builder.Services.AddScoped<IReferenceConstituencyHandler, ReferenceConstituencyHandler>();
#endregion 

#region Reports
builder.Services.AddScoped<ICreateReportsHandler, CreateReportsHandler>();
builder.Services.AddScoped<IReportsHandler, ReportsHandler>();
builder.Services.AddScoped<IReportsTermDepositsHandler, ReportsTermDepositsHandler>();
builder.Services.AddScoped<IReportsJewelLoanHandler, ReportsJewelLoanHandler>();
builder.Services.AddScoped<IReportsMemberHandler, ReportsMemberHandler>();
builder.Services.AddScoped<IReportsLoanHandler, ReportsLoanHandler>();
builder.Services.AddScoped<IReportsFinalAccountsHandler, ReportsFinalAccountsHandler>();
builder.Services.AddScoped<IReportsAccountHandler, ReportsAccountHandler>();
builder.Services.AddScoped<IReportsCertificateHandler, ReportsCertificateHandler>();
builder.Services.AddScoped<IReportsITHandler, ReportsITHandler>();
builder.Services.AddScoped<IReportsEmployeeHandler, ReportsEmployeeHandler>();
//builder.Services.AddScoped<IReportsAudit, ReportsAudit>();
builder.Services.AddScoped<IReportsGBHandler , ReportsGBHandler>();
#endregion 

#region TermDeposit
builder.Services.AddScoped<ITermDepositMasterHandler, TermDepositMasterHandler>();
builder.Services.AddScoped<ITermDepositTrnHandler, TermDepositTrnHandler>();
builder.Services.AddScoped<ITermDepositMemberHandler, TermDepositMemberHandler>();
builder.Services.AddScoped<ITermDepositSchemeHandler, TermDepositSchemeHandler>();
builder.Services.AddScoped<ITermDepositLoanEligibleTemplateHandler, TermDepositLoanEligibleTemplateHandler>();
builder.Services.AddScoped<ITermDepositROITemplateHandler, TermDepositROITemplateHandler>();
builder.Services.AddScoped<ITermDepositIntCalcCalendarHandler, TermDepositIntCalcCalendarHandler>();
builder.Services.AddScoped<ITermDepositFCTemplateHandler, TermDepositFCTemplateHandler>();
#endregion 

#region Pay
builder.Services.AddScoped<IPayInitHandler, PayInitHandler>();
builder.Services.AddScoped<IPaySlipHandler, PaySlipHandler>();
builder.Services.AddScoped<IEmpPFHandler, EmpPFHandler>();
builder.Services.AddScoped<IPayPFTemplateHandler, PayPFTemplateHandler>();
builder.Services.AddScoped<IPayPFRoiTemplateHandler, PayPFRoiTemplateHandler>();
builder.Services.AddScoped<IPayComponentHandler, PayComponentHandler>();
builder.Services.AddScoped<IPayComponentAssignmentsHandler , PayComponentAssignmentsHandler>();
builder.Services.AddScoped<IPayGenInfoHandler, PayGenInfoHandler>();
builder.Services.AddScoped<IPayTemplateHandler, PayTemplateHandler>();
#endregion 

#region Deposit
builder.Services.AddScoped<IDepositMastersHandler, DepositMastersHandler>();
builder.Services.AddScoped<IDepositTrnHandler, DepositTrnHandler>();
builder.Services.AddScoped<IDepositOptionsHandler, DepositOptionsHandler>();
builder.Services.AddScoped<IDepositRoiTemplatesHandler, DepositRoiTemplatesHandler>();
#endregion 

#region ECS Demand Calculation
#endregion 

#region Mem Demand
builder.Services.AddScoped<IMemDemandMasterHandler, MemDemandMasterHandler>();
builder.Services.AddScoped<IMemCollectionPriorityHandler, MemCollectionPriorityHandler>();
#endregion 

builder.Services.AddScoped<INewAccountNoHandler, NewAccountNoHandler>();

builder.Services.AddScoped<IVerifyHandler, VerifyHandler>();
//builder.Services.AddScoped<IVerifyRepository, VerifyRepository>();

builder.Services.AddScoped<IUtilityHandler, UtilityHandler>();
builder.Services.AddScoped<ILoanSchemeHandler, LoanSchemeHandler>();

builder.Services.AddScoped<IJwtService, JwtService>();

builder.Services.AddScoped<ITransactionsHandler, TransactionsHandler>();

#region staging
builder.Services.AddScoped<IStagingMasterHandler, StagingMasterHandler>();
builder.Services.AddScoped<IStagingDetailsHandler, StagingDetailsHandler>();
builder.Services.AddScoped<IStagingHistoryHandler, StagingHistoryHandler>();
builder.Services.AddScoped<IStagingBalanceHandler, StagingBalanceHandler>();
#endregion 

#region SBAccount
builder.Services.AddScoped<ISBCAMasterHandler, SBCAMasterHandler>();
builder.Services.AddScoped<ISBCASchemesHandler, SBCASchemesHandler>();
#endregion 

#region Report Servces
//builder.Services.AddScoped<IInstant_Reports, Instant_Reports>();
#endregion 

#region Menu Services
builder.Services.AddScoped<IMenuMainHandler, MenuMainHandler>();
#endregion 

#region user
builder.Services.AddScoped <IUserHandler, UserHandler>();
#endregion 

#region DayProcess
builder.Services.AddScoped<ICalendarHandler, CalendarHandler>();

#endregion 

#region Locker
builder.Services.AddScoped<ILockerSizeMasterHandler, LockerSizeMasterHandler>();
builder.Services.AddScoped<ILockerStatusMasterHandler, LockerStatusMasterHandler>();
builder.Services.AddScoped<ILockerSettingsHandler, LockerSettingsHandler>();
builder.Services.AddScoped<ILockerRentTemplateHandler, LockerRentTemplateHandler>();
builder.Services.AddScoped<ILockersHandler, LockersHandler>();
builder.Services.AddScoped<ILockerAllotmentsHandler, LockerAllotmentsHandler>();
builder.Services.AddScoped<ILockerRentAdjustmentsHandler, LockerRentAdjustmentsHandler>();
builder.Services.AddScoped<ILockerClosuresHandler, LockerClosuresHandler>();
#endregion 

var app = builder.Build();
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}


app.UseHttpsRedirection();

/// Use CORS policy

app.UseCors("AllowBlazor");

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// A Blazor framework file requested while a build is rewriting bin/ comes back 404. Browsers may keep that
// 404 and replay it on later loads, so WebAssembly never starts until the user clears the cache. Mark every
// failed /_framework or /_content response no-store so the next load always asks the server again.
app.Use(async (http, next) =>
{
    if (http.Request.Path.StartsWithSegments("/_framework") || http.Request.Path.StartsWithSegments("/_content"))
    {
        http.Response.OnStarting(() =>
        {
            if (http.Response.StatusCode >= 400)
                http.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
    }
    await next();
});

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Infin8.Coapp.UI.Client._Imports).Assembly);

app.UseHttpsRedirection();
app.UseAuthentication();
app.Use(async (http, next) =>
{
    if (http.User.Identity?.IsAuthenticated == true
        && decimal.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
    {
        var db = http.RequestServices.GetRequiredService<CSISContext>();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        var claimStamp = http.User.FindFirstValue("SecurityStamp");
        if (user is null || !user.Is_Active || user.Is_Account_Closed || user.Is_Locked
            || (user.Security_Stamp is not null && user.Security_Stamp != claimStamp)
            || user.BrCode != http.User.FindFirstValue("BrCode")
            || !(user.Role ?? "").Split(',', StringSplitOptions.TrimEntries).SequenceEqual(
                (http.User.FindFirstValue("Roles") ?? "").Split(',', StringSplitOptions.TrimEntries)))
        {
            // A revoked session must not prevent the user from signing in again.
            http.User = new ClaimsPrincipal(new ClaimsIdentity());
            BrowserAuthentication.ClearSession(http);
            if (BrowserAuthentication.IsSignInOrOut(http.Request.Path))
                await next();
            else if (BrowserAuthentication.IsPageNavigation(http.Request))
                BrowserAuthentication.RedirectToLogin(http);
            else
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (user.Must_Change_Password)
        {
            var path = http.Request.Path;
            var allowed = path.StartsWithSegments("/change-password")
                || path.StartsWithSegments("/api/Auth/change-password", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/api/Auth/me", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/api/Auth/logout", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/_framework")
                || path.StartsWithSegments("/_content")
                || path.StartsWithSegments("/css")
                || path.StartsWithSegments("/js")
                || path.StartsWithSegments("/lib");
            if (!allowed)
            {
                if (path.StartsWithSegments("/api")) http.Response.StatusCode = StatusCodes.Status403Forbidden;
                else http.Response.Redirect("/change-password");
                return;
            }
        }
        // Spec 37 §4.2: until the society has finished onboarding, its users reach only the onboarding wizard.
        // The flag is read live (not from the token), and only for requests the gate would refuse.
        if (!OnboardingGateAllows(http.Request.Path)
            && !await http.RequestServices.GetRequiredService<IOnboardingHandler>().IsOnboardingCompleteAsync(user.BrCode))
        {
            if (http.Request.Path.StartsWithSegments("/api"))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                await http.Response.WriteAsJsonAsync(new { Message = "Onboarding is not complete for this society." });
            }
            else http.Response.Redirect("/onboarding");
            return;
        }
        // Spec 46: an ECS society transacts only on a begun day. Read live, so Day End stops every session at once.
        if (!OnboardingGateAllows(http.Request.Path) && !BusinessDayGate.AlwaysAllows(http.Request.Path))
        {
            var day = await http.RequestServices.GetRequiredService<ICalendarHandler>().GetDayStateAsync(user.BrCode ?? "");
            if (BusinessDayGate.RedirectFor(http.Request, http.User, day) is { } target)
            {
                await BusinessDayGate.RefuseAsync(http, target);
                return;
            }
        }
    }
    await next();
});
app.UseAuthorization();

app.MapControllers();
// Enable static file serving from wwwroot
app.UseStaticFiles();

app.Run();

// Spec 37 §4.2: what a society that has not finished onboarding may still reach. The onboarding page and API, the
// session endpoints (api/Auth: me, logout, refresh, change-password), sign-in and sign-out pages, the Blazor framework
// and circuit, and static assets (a non-API path whose last segment has a file extension is never a page).
static bool OnboardingGateAllows(PathString path) =>
    path.StartsWithSegments("/onboarding", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/api/onboarding", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/api/Auth", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/logout", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/change-password", StringComparison.OrdinalIgnoreCase)
    || path.StartsWithSegments("/_framework")
    || path.StartsWithSegments("/_content")
    || path.StartsWithSegments("/_blazor")
    || (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && System.IO.Path.HasExtension(path.Value));
