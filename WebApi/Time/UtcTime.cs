namespace WebApi.Time;

public static class UtcTime
{
    public static DateTime Now(TimeProvider timeProvider)
    {
        return TruncateToMicroseconds(timeProvider.GetUtcNow().UtcDateTime);
    }

    public static DateTime TruncateToMicroseconds(DateTime value)
    {
        // решение: время усекается до микросекунды, иначе createdAt из памяти и из базы расходится.
        return new DateTime(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
    }
}
