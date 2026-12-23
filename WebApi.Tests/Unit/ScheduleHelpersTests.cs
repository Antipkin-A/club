using WebApi.Schedule;
using WebApi.Time;

namespace WebApi.Tests.Unit;

[TestClass]
public class ScheduleHelpersTests
{
    [TestMethod]
    public void TryParseUtc_ParsesIsoWithZWithoutOffsetAndWithOffset()
    {
        Assert.IsTrue(IsoDateTimeParser.TryParseUtc("2030-05-10T12:30:45Z", out var withZ));
        Assert.AreEqual(DateTimeKind.Utc, withZ.Kind);
        Assert.AreEqual(new DateTime(2030, 5, 10, 12, 30, 45, DateTimeKind.Utc), withZ);

        Assert.IsTrue(IsoDateTimeParser.TryParseUtc("2030-05-10T12:30:45", out var withoutOffset));
        Assert.AreEqual(withZ, withoutOffset);

        Assert.IsTrue(IsoDateTimeParser.TryParseUtc("2030-05-10T15:30:45+03:00", out var withOffset));
        Assert.AreEqual(withZ, withOffset);
    }

    [TestMethod]
    public void TryParseUtc_TruncatesToMicroseconds()
    {
        Assert.IsTrue(IsoDateTimeParser.TryParseUtc("2030-05-10T12:30:45.1234567Z", out var parsed));

        Assert.AreEqual(0, parsed.Ticks % 10);
        Assert.AreEqual(
            new DateTime(2030, 5, 10, 12, 30, 45, DateTimeKind.Utc).AddTicks(1_234_560),
            parsed);
    }

    [TestMethod]
    public void TryParseUtc_RejectsInvalidValues()
    {
        foreach (var value in new[]
        {
            null,
            string.Empty,
            "abc",
            "2030-05-10",
            "2030-13-01T00:00:00Z",
            "2030-05-10T25:00:00Z"
        })
        {
            Assert.IsFalse(IsoDateTimeParser.TryParseUtc(value, out _), $"Expected reject for '{value}'.");
        }
    }

    [TestMethod]
    public void ScheduleCursorCodec_RoundTrips()
    {
        var startsAt = new DateTime(2030, 5, 10, 12, 30, 45, DateTimeKind.Utc);

        var token = ScheduleCursorCodec.Encode(startsAt, 777);

        Assert.IsTrue(ScheduleCursorCodec.TryDecode(token, out var cursor));
        Assert.IsNotNull(cursor);
        Assert.AreEqual(startsAt, cursor!.StartsAt);
        Assert.AreEqual(777, cursor.ClassId);
    }

    [TestMethod]
    public void ScheduleCursorCodec_RejectsMalformedTokens()
    {
        foreach (var token in new[]
        {
            string.Empty,
            "   ",
            "not-a-token",
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("abc")),
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("1:2:3")),
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("999999999999999999999999:1"))
        })
        {
            Assert.IsFalse(ScheduleCursorCodec.TryDecode(token, out _), $"Expected reject for '{token}'.");
        }
    }
}
