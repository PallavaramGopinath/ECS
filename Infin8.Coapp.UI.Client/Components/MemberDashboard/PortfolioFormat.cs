using System.Globalization;

namespace Infin8.Coapp.UI.Client.Components.MemberDashboard;

internal static class PortfolioFormat
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    public static string Money(double? value) => (value ?? 0).ToString("N2", India);
    public static string Day(DateTime? date) => date?.ToString("dd MMM yyyy", India) ?? "—";
    public static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    public static string Term(int months, int days) => string.Join(" ", new[] {
        months > 0 ? $"{months} months" : null, days > 0 ? $"{days} days" : null }.OfType<string>());
}
