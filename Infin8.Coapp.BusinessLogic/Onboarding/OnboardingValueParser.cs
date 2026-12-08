using System.Globalization;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Spec 37 §5.2: turns a raw staged cell into its typed value — string (Text, List, Code, Y/N), DateTime (Date), double
    /// (Amount, Rate) or long (WholeRupees, Integer). The error text is shown to the society as is. No database.
    /// </summary>
    public static class OnboardingValueParser
    {
        static readonly string[] DateFormats =
            ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "dd-MMM-yyyy", "d-MMM-yyyy"];

        public static bool TryParse(OnbColumn column, string raw, DateTime positionDate, out object? value, out string? error)
        {
            value = null;
            error = null;
            raw = raw.Trim();
            if (raw.StartsWith(OnboardingWorkbookReader.ErrorPrefix, StringComparison.Ordinal))
                return Fail($"the cell shows an Excel error ({raw[OnboardingWorkbookReader.ErrorPrefix.Length..]}). Type the value instead of a formula.", out error);

            switch (column.Type)
            {
                case OnbType.Text:
                case OnbType.Code:
                    int max = column.MaxLength > 0 ? column.MaxLength : 20;
                    if (raw.Length > max) return Fail($"'{Short(raw)}' is longer than {max} characters.", out error);
                    value = raw;
                    return true;

                case OnbType.YN:
                case OnbType.List:
                    var values = column.Type == OnbType.YN ? OnboardingSchema.YesNo : column.Values;
                    var match = MatchList(raw, values);
                    if (match == null) return Fail($"'{Short(raw)}' is not one of {string.Join(", ", values)}.", out error);
                    value = match;
                    return true;

                case OnbType.Date:
                    if (!TryDate(raw, out var date)) return Fail($"'{Short(raw)}' is not a date. Enter it as dd-mm-yyyy.", out error);
                    if (!column.AllowFuture && date.Date > positionDate.Date)
                        return Fail($"{date:dd-MM-yyyy} is after the position date {positionDate:dd-MM-yyyy}.", out error);
                    value = date.Date;
                    return true;

                case OnbType.Amount:
                case OnbType.WholeRupees:
                case OnbType.Rate:
                    if (!double.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                            CultureInfo.InvariantCulture, out var number) || double.IsNaN(number) || double.IsInfinity(number))
                        return Fail($"'{Short(raw)}' is not a number. Enter digits only, with no ₹, commas or brackets.", out error);
                    if (number < 0) return Fail($"{raw} is negative. Enter amounts as positive numbers; the column gives the direction.", out error);
                    if (column.Type == OnbType.WholeRupees)
                    {
                        if (!IsWhole(number)) return Fail($"{raw} has paise. This column takes whole rupees.", out error);
                        value = (long)Math.Round(number);
                        return true;
                    }
                    if (!HasAtMostTwoDecimals(number)) return Fail($"{raw} has more than 2 decimals.", out error);
                    if (column.Type == OnbType.Rate && number > 100) return Fail($"{raw} is above 100. Enter a rate as a percentage, for example 9.5.", out error);
                    value = Math.Round(number, 2, MidpointRounding.AwayFromZero);
                    return true;

                case OnbType.Integer:
                    if (!double.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var whole)
                        || !IsWhole(whole))
                        return Fail($"'{Short(raw)}' is not a whole number.", out error);
                    if (whole < 0) return Fail($"{raw} is negative.", out error);
                    value = (long)Math.Round(whole);
                    return true;
            }
            return Fail("unknown column type.", out error);
        }

        /// <summary>Case-insensitive; spaces and hyphens count as underscores ("Member loan" = MEMBER_LOAN; "Yes" = Y).</summary>
        public static string? MatchList(string raw, IEnumerable<string> values)
        {
            static string Norm(string s) => new string(s.Trim().ToUpperInvariant().Select(ch => ch is ' ' or '-' ? '_' : ch).ToArray());
            var n = Norm(raw);
            if (n is "YES") n = "Y";
            if (n is "NO") n = "N";
            return values.FirstOrDefault(v => Norm(v) == n);
        }

        public static bool TryDate(string raw, out DateTime date)
        {
            if (DateTime.TryParseExact(raw, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return true;
            // A date typed into a cell formatted as a number arrives as its Excel serial number.
            if (double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000)
            {
                date = DateTime.FromOADate(Math.Floor(serial));
                return true;
            }
            date = default;
            return false;
        }

        static bool IsWhole(double d) => Math.Abs(d - Math.Round(d)) < 1e-9;
        static bool HasAtMostTwoDecimals(double d) => Math.Abs(d * 100 - Math.Round(d * 100)) < 1e-6;
        static string Short(string s) => s.Length <= 40 ? s : s[..40] + "…";

        static bool Fail(string message, out string? error)
        {
            error = message;
            return false;
        }

        /// <summary>Spec 37 §14: Aadhaar as XXXX XXXX 1234 and PAN as XXXXX1234X in every output.</summary>
        public static string MaskAadhaar(string? aadhaar)
        {
            var digits = new string((aadhaar ?? "").Where(char.IsDigit).ToArray());
            return digits.Length < 4 ? "XXXX XXXX XXXX" : "XXXX XXXX " + digits[^4..];
        }

        public static string MaskPan(string? pan)
        {
            var p = (pan ?? "").Trim().ToUpperInvariant();
            return p.Length == 10 ? "XXXXX" + p[5..9] + "X" : "XXXXXXXXXX";
        }
    }
}
