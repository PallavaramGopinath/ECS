using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Utility;

public static class EcsNeftBanks
{
    public static EcsNeftBank? FromName(string? name)
    {
        var value = name?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(value)) return null;
        var firstWord = value.Split([' ', '-', '/'], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (firstWord is "TNSC" or "TNSCB" || value.StartsWith("TAMIL NADU STATE CO", StringComparison.Ordinal))
            return EcsNeftBank.Tnsc;
        if (firstWord is "SBI" or "SBIN" || value.StartsWith("STATE BANK OF INDIA", StringComparison.Ordinal))
            return EcsNeftBank.Sbi;
        return null;
    }

    public static string Name(EcsNeftBank bank) => bank == EcsNeftBank.Tnsc ? "TNSC Bank" : "State Bank of India";
}
