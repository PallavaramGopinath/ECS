namespace Infin8.Coapp.Utility;

public static class LoginNavigation
{
    public static string GetSafeReturnUrl(string? returnUrl)
    {
        // Only root-relative application URLs may be used after sign-in.
        if (string.IsNullOrEmpty(returnUrl) || returnUrl[0] != '/'
            || (returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\'))
            || returnUrl.Any(char.IsControl))
            return "/";

        var path = returnUrl.Split('?', '#')[0];
        return path.Equals("/login", StringComparison.OrdinalIgnoreCase) ? "/" : returnUrl;
    }

    public static string GetLoginPath(string? returnUrl) =>
        "/login?returnUrl=" + Uri.EscapeDataString(GetSafeReturnUrl(returnUrl));
}
