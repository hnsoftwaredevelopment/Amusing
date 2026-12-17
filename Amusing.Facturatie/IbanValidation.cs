using IbanNet;

namespace Amusing.Facturatie;

public static class IbanValidation
{
    private static readonly IbanValidator Validator = new();

    public static string Normalize(string? value) => string.Concat((value ?? "").Where(c => !char.IsWhiteSpace(c))
        .Select(c => char.IsAsciiLetterLower(c) ? char.ToUpperInvariant(c) : c));

    public static bool IsValid(string? value)
    {
        var normalized = Normalize(value);
        return normalized.Length is >= 15 and <= 34
            && normalized.All(char.IsAsciiLetterOrDigit)
            && Validator.Validate(normalized).IsValid;
    }

    public static bool TryNormalizeOptional(string? value, out string normalized)
    {
        normalized = Normalize(value);
        return normalized.Length == 0 || IsValid(normalized);
    }
}
