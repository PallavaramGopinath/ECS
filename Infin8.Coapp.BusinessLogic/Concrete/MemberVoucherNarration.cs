using System.Text;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.BusinessLogic;

public sealed record MemberVoucherNarration(string? MemberNo, string? PerNo, string? Name)
{
    private const int VoucherLineNarrationLength = 100;
    private const int MaxReferenceLength = 60;   // "Cheque No " and a 50-character number

    public MemberVoucherNarration(mem_master member) : this(member.memberno, member.perno, member.membername) { }

    public string Format(string? reference = null)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(MemberNo)) parts.Add($"Mem No {MemberNo.Trim()}");
        if (!string.IsNullOrWhiteSpace(PerNo)) parts.Add($"Per.No {PerNo.Trim()}");
        if (!string.IsNullOrWhiteSpace(Name)) parts.Add(Name.Trim());
        if (!string.IsNullOrWhiteSpace(reference)) parts.Add(reference.Trim());
        return FitVoucherText(string.Join(", ", parts), VoucherLineNarrationLength);
    }

    /// <summary>
    /// The Maker's text, or the default when there is none. The reference (loan, RD, FD or cheque number) is always kept:
    /// it is added when the text leaves it out, and the text gives way when both do not fit.
    /// </summary>
    public string Format(string? reference, string? edited)
    {
        if (string.IsNullOrWhiteSpace(edited)) return Format(reference);
        var text = edited.Trim();
        reference = FitVoucherText(reference?.Trim() ?? "", MaxReferenceLength);
        if (reference.Length == 0 || Mentions(text, reference)) return FitVoucherText(text, VoucherLineNarrationLength);
        var suffix = ", " + reference;
        return FitVoucherText(text, VoucherLineNarrationLength - suffix.EnumerateRunes().Count()).TrimEnd(' ', ',') + suffix;
    }

    // "Loan No: 12" is not mentioned by "Loan No: 123".
    private static bool Mentions(string text, string reference)
    {
        for (var at = text.IndexOf(reference, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = text.IndexOf(reference, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + reference.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
        }
        return false;
    }

    internal static string FitVoucherText(string text, int maxCharacters)
    {
        // PostgreSQL counts Unicode characters while .NET indexes UTF-16 code units.
        var length = 0;
        foreach (var character in text.EnumerateRunes())
        {
            if (maxCharacters-- == 0) return text[..length];
            length += character.Utf16SequenceLength;
        }
        return text;
    }
}
