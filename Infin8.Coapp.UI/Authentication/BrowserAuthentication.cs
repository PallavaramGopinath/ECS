using Infin8.Coapp.Utility;

namespace Infin8.Coapp.UI.Authentication;

public static class BrowserAuthentication
{
    public static bool IsPageNavigation(HttpRequest request) =>
        HttpMethods.IsGet(request.Method)
        && !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
        && request.GetTypedHeaders().Accept?.Any(x =>
            string.Equals(x.MediaType.Value, "text/html", StringComparison.OrdinalIgnoreCase)) == true;

    public static void RedirectToLogin(HttpContext context) =>
        context.Response.Redirect(LoginNavigation.GetLoginPath(
            context.Request.PathBase + context.Request.Path + context.Request.QueryString));

    public static bool IsSignInOrOut(PathString path) =>
        path.Equals(new PathString("/login"))
        || path.Equals(new PathString("/logout"))
        || path.Equals(new PathString("/api/Auth/login"))
        || path.Equals(new PathString("/api/Auth/logout"));

    public static void ClearSession(HttpContext context)
    {
        var options = new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None, Path = "/" };
        context.Response.Cookies.Delete("auth-token", options);
        context.Response.Cookies.Delete("refresh-token", options);
    }
}
