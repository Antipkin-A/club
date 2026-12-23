using System.Globalization;
using System.Text.RegularExpressions;

namespace WebApi.Time;

public static class IsoDateTimeParser
{
    private static readonly Regex Pattern = new(
        @"^\d{4}-\d{2}-\d{2}[Tt ]\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?([Zz]|[+-]\d{2}:?\d{2})?$",
        RegexOptions.CultureInvariant);

    public static bool TryParseUtc(string? value, out DateTime result)
    {
        result = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();

        if (!Pattern.IsMatch(trimmed))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return false;
        }

        result = UtcTime.TruncateToMicroseconds(parsed.UtcDateTime);

        return true;
    }
}
