using System.Text;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.BusinessLogic;

public sealed record MemberVoucherNarration(string? MemberNo, string? PerNo, string? Name)
{
    private const int VoucherLineNarrationLength = 100;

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
