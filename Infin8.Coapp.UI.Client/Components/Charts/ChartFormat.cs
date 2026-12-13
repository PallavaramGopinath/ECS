using System.Globalization;

namespace Infin8.Coapp.UI.Client.Components.Charts;

/// <summary>One slice of a <see cref="DonutChart"/>. A null colour takes the next palette colour.</summary>
public sealed record ChartSlice(string Label, double Value, string? Color = null, string? Note = null);

/// <summary>One series of a <see cref="BarChart"/>: one value per category.</summary>
public sealed record ChartSeries(string Name, string Color, IReadOnlyList<double> Values);

/// <summary>
/// Rupee formatting for the dashboard and its charts. Indian digit grouping (12,00,71,893) is done by hand so it
/// does not depend on the ICU data the browser loads.
/// </summary>
public static class ChartFormat
{
    /// <summary>Colourful, distinguishable palette (indigo, teal, amber, coral, violet, sky, pink, green, slate).</summary>
    public static readonly string[] Palette =
    {
        "#4F46E5", "#0D9488", "#F59E0B", "#E45626", "#7C3AED", "#0EA5E9", "#DB2777", "#16A34A", "#64748B"
    };

    public static string Color(int index) => Palette[((index % Palette.Length) + Palette.Length) % Palette.Length];

    /// <summary>Whole rupees with Indian grouping: ₹12,00,71,893 (negative: −₹500).</summary>
    public static string Rupees(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        var text = "₹" + Group((long)Math.Abs(rounded));
        return rounded < 0 ? "−" + text : text;
    }

    /// <summary>Compact rupees for tiles and axes: ₹15.87 Cr, ₹8.77 L, ₹42.5 K, ₹950.</summary>
    public static string Compact(double value, bool symbol = true)
    {
        var abs = Math.Abs(value);
        var sign = value < 0 ? "−" : "";
        var prefix = symbol ? "₹" : "";
        string body;
        if (abs >= 1_00_00_000) body = (abs / 1_00_00_000).ToString("0.##", CultureInfo.InvariantCulture) + " Cr";
        else if (abs >= 1_00_000) body = (abs / 1_00_000).ToString("0.##", CultureInfo.InvariantCulture) + " L";
        else if (abs >= 1_000) body = (abs / 1_000).ToString("0.#", CultureInfo.InvariantCulture) + " K";
        else body = Math.Round(abs).ToString("0", CultureInfo.InvariantCulture);
        return sign + prefix + body;
    }

    /// <summary>A count with Indian grouping: 1,302.</summary>
    public static string Count(int value) => (value < 0 ? "−" : "") + Group(Math.Abs((long)value));

    public static string Percent(double part, double whole) =>
        whole <= 0 ? "0%" : (part / whole * 100).ToString(part / whole >= 0.1 ? "0" : "0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>Indian grouping: the last three digits, then pairs.</summary>
    public static string Group(long value)
    {
        var digits = value.ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= 3) return digits;
        var head = digits[..^3];
        var parts = new List<string>();
        while (head.Length > 2)
        {
            parts.Insert(0, head[^2..]);
            head = head[..^2];
        }
        if (head.Length > 0) parts.Insert(0, head);
        return string.Join(",", parts) + "," + digits[^3..];
    }

    /// <summary>SVG numbers always use a dot, whatever the browser culture.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
