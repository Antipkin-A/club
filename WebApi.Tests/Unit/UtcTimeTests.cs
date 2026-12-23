using WebApi.Time;

namespace WebApi.Tests.Unit;

[TestClass]
public class UtcTimeTests
{
    [TestMethod]
    public void TruncateToMicroseconds_TruncatesSubMicrosecondTicksAndSetsUtc()
    {
        var input = new DateTime(2026, 9, 22, 10, 20, 30, DateTimeKind.Utc).AddTicks(1_234_567);

        var actual = UtcTime.TruncateToMicroseconds(input);

        Assert.AreEqual(DateTimeKind.Utc, actual.Kind);
        Assert.AreEqual(0, actual.Ticks % 10);
        Assert.IsTrue(input.Ticks - actual.Ticks is > 0 and < 10);
        Assert.AreEqual(actual, input.AddTicks(-(input.Ticks % 10)));
    }

    [TestMethod]
    public void Now_UsesProviderAndTruncatesToMicroseconds()
    {
        var now = new DateTimeOffset(2026, 9, 22, 10, 20, 30, TimeSpan.Zero).AddTicks(1_234_567);
        var provider = new FixedTimeProvider(now);

        var actual = UtcTime.Now(provider);

        var expected = now.UtcDateTime.AddTicks(-(now.UtcDateTime.Ticks % 10));

        Assert.AreEqual(DateTimeKind.Utc, actual.Kind);
        Assert.AreEqual(expected, actual);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }
    }
}
