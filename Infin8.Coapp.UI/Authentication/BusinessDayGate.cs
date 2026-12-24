using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.UI.Authentication;

/// <summary>
/// Spec 46: an ECS society works only on a begun day. While no day is open its users reach Day Begin (Admin), the waiting
/// page and read-only reports. While one is open, a session dated differently must sign in again.
/// </summary>
public static class BusinessDayGate
{
    /// <summary>Set on a refused API call: the page the browser must open. TokenRefreshHandler (WASM) follows it.</summary>
    public const string Header = "X-Business-Day-Redirect";
    public const string SignInAgain = "/login?dayChanged=true";

    // Reachable in every state. The endpoints check their own roles.
    private static readonly string[] Always =
    [
        "/day-begin", "/day-closed", "/api/BusinessDay/state", "/api/BusinessDay/day-begin",
        "/support", "/support-tickets", "/support-queue", "/api/support", "/help",
        "/society-admin-onboarding", "/api/society-onboarding"
    ];

    // Read-only pages and their endpoints. The POSTs under the report controllers only print.
    private static readonly string[] Reports =
    [
        "/utility-emi-schedule", "/account-transaction-explorer", "/api/account-explorer", "/api/catalogue-reports", "/api/Print",
        "/api/ReportsAccount", "/api/ReportsAudit", "/api/ReportsCertificate", "/api/ReportsEmployee", "/api/ReportsGB",
        "/api/ReportsIT", "/api/ReportsJL", "/api/ReportsLoan", "/api/ReportsMember", "/api/ReportsTD", "/api/ReportsUtility"
    ];

    private static readonly string[] ReportLookups =
    [
        "/api/Member/GetMemberDetails", "/api/Transaction/GetAllLedgers", "/api/Dividend/GetPbleMasterData",
        "/api/ecsdemand/Lines", "/api/ecsdemand/ReportHistory", "/api/ecsdemand/StopList",
        "/api/ecsdemand/SalaryLists", "/api/loansanction/DisbursementVoucher", "/api/BusinessDay"
    ];

    // The next financial year can be created only while no day is open (spec 46 §3.4).
    private static readonly string[] AdminSetup =
        ["/day-end", "/create-financial-year", "/calendar", "/api/Accounts/create-year", "/api/BusinessDay/calendar-year"];

    public static bool AlwaysAllows(PathString path) => Matches(path, Always);

    public static bool AllowsWhileClosed(HttpRequest request, ClaimsPrincipal user) =>
        request.Path.Value!.StartsWith("/report-", StringComparison.OrdinalIgnoreCase)
        || request.Path.Value.StartsWith("/reports-", StringComparison.OrdinalIgnoreCase)
        || Matches(request.Path, Reports)
        || (HttpMethods.IsGet(request.Method) && Matches(request.Path, ReportLookups))
        || (user.IsInRole("Admin") && Matches(request.Path, AdminSetup));

    /// <summary>The page to send the user to, or null when the request may continue.</summary>
    public static string? RedirectFor(HttpRequest request, ClaimsPrincipal user, BusinessDayStateVM day)
    {
        if (!day.Enforced) return null;
        if (day.State == DayState.Open)
            return SessionDate(user.Claims) == day.OpenDate?.Date ? null : SignInAgain;
        return AllowsWhileClosed(request, user) ? null : day.State != DayState.Error && user.IsInRole("Admin") ? "/day-begin" : "/day-closed";
    }

    public static async Task RefuseAsync(HttpContext http, string target)
    {
        if (!http.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            http.Response.Redirect(target);
            return;
        }
        var message = target == SignInAgain
            ? "The business day has changed. Sign in again to continue."
            : "The business day is not open. Day Begin must be done first.";
        http.Response.StatusCode = StatusCodes.Status409Conflict;
        http.Response.Headers[Header] = target;
        await http.Response.WriteAsJsonAsync(new { message, errorMessage = message });
    }

    /// <summary>
    /// True when a silent refresh would move the session to another business date. A page left open keeps the old date in
    /// memory, so its user must sign in again. Reads the expired token without validating it: the refresh token authenticates.
    /// </summary>
    public static bool DateChanged(string? accessToken, BusinessDayStateVM day)
    {
        var date = ReadDate(accessToken);
        return day.Enforced && date.HasValue && date != day.SessionDate?.Date;
    }

    public static string? Branch(string? accessToken) => Read(accessToken)?.FirstOrDefault(c => c.Type == "BrCode")?.Value;

    private static DateTime? ReadDate(string? accessToken) => Read(accessToken) is { } claims ? SessionDate(claims) : null;

    private static IEnumerable<Claim>? Read(string? accessToken)
    {
        var handler = new JwtSecurityTokenHandler();
        return handler.CanReadToken(accessToken) ? handler.ReadJwtToken(accessToken).Claims : null;
    }

    private static DateTime? SessionDate(IEnumerable<Claim> claims) =>
        DateTime.TryParse(claims.FirstOrDefault(c => c.Type == "CurrentDate")?.Value, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date.Date : null;

    private static bool Matches(PathString path, string[] prefixes) =>
        prefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
}
