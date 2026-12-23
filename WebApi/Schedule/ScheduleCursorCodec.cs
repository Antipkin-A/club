using System.Globalization;
using System.Text;

namespace WebApi.Schedule;

public sealed record ScheduleCursor(DateTime StartsAt, long ClassId);

public static class ScheduleCursorCodec
{
    public static string Encode(DateTime startsAt, long classId)
    {
        var payload = $"{startsAt.Ticks}:{classId}";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));

        return encoded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryDecode(string token, out ScheduleCursor? cursor)
    {
        cursor = null;

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var base64 = token.Replace('-', '+').Replace('_', '/');

            switch (base64.Length % 4)
            {
                case 2:
                    base64 += "==";
                    break;
                case 3:
                    base64 += "=";
                    break;
                case 1:
                    return false;
            }

            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            var parts = payload.Split(':');

            if (parts.Length != 2)
            {
                return false;
            }

            if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                || ticks < DateTime.MinValue.Ticks
                || ticks > DateTime.MaxValue.Ticks)
            {
                return false;
            }

            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var classId))
            {
                return false;
            }

            cursor = new ScheduleCursor(new DateTime(ticks, DateTimeKind.Utc), classId);

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
