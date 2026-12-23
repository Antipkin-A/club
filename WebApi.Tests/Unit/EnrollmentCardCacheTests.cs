using Common.Caching;
using Moq;
using WebApi.Caching;
using WebApi.Contracts.Enrollments;

namespace WebApi.Tests.Unit;

[TestClass]
public class EnrollmentCardCacheTests
{
    [TestMethod]
    public async Task GetAsync_WithoutVersion_UsesZeroAndReturnsCachedCard()
    {
        var card = CreateCard();
        var cache = new Mock<ICacheService>();

        cache
            .Setup(x => x.GetAsync<string>("enrollment-card:version:5", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        cache
            .Setup(x => x.GetAsync<EnrollmentCardResponse>(
                "enrollment-card:5:7:0",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(card);

        var service = new EnrollmentCardCache(cache.Object);

        var result = await service.GetAsync(5, 7);

        Assert.AreEqual("0", result.Version);
        Assert.AreSame(card, result.Response);
    }

    [TestMethod]
    public async Task GetAsync_WithVersion_UsesVersionedKey()
    {
        var card = CreateCard();
        var cache = new Mock<ICacheService>();

        cache
            .Setup(x => x.GetAsync<string>("enrollment-card:version:5", It.IsAny<CancellationToken>()))
            .ReturnsAsync("v1");
        cache
            .Setup(x => x.GetAsync<EnrollmentCardResponse>(
                "enrollment-card:5:7:v1",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(card);

        var service = new EnrollmentCardCache(cache.Object);

        var result = await service.GetAsync(5, 7);

        Assert.AreEqual("v1", result.Version);
        Assert.AreSame(card, result.Response);
    }

    [TestMethod]
    public async Task SetAsync_UsesProvidedVersionAndDefaultTtl()
    {
        var card = CreateCard();
        var cache = new Mock<ICacheService>();

        var service = new EnrollmentCardCache(cache.Object);

        await service.SetAsync(5, 7, "v1", card);

        cache.Verify(
            x => x.SetAsync(
                "enrollment-card:5:7:v1",
                card,
                null,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task InvalidateAsync_SetsNewVersionForEachDistinctUser()
    {
        var cache = new Mock<ICacheService>();
        var stored = new Dictionary<string, string>();

        cache
            .Setup(x => x.SetAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, TimeSpan?, CancellationToken>((key, value, _, _) => stored[key] = value)
            .Returns(Task.CompletedTask);

        var service = new EnrollmentCardCache(cache.Object);

        await service.InvalidateAsync(new[] { 1L, 2L, 1L });

        Assert.AreEqual(2, stored.Count);
        Assert.IsTrue(stored.ContainsKey("enrollment-card:version:1"));
        Assert.IsTrue(stored.ContainsKey("enrollment-card:version:2"));
        Assert.IsTrue(stored.Values.All(x => !string.IsNullOrWhiteSpace(x)));
        Assert.AreNotEqual(stored["enrollment-card:version:1"], stored["enrollment-card:version:2"]);

        cache.Verify(
            x => x.SetAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                TimeSpan.FromHours(1),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    private static EnrollmentCardResponse CreateCard()
    {
        return new EnrollmentCardResponse
        {
            Id = 7,
            Status = "active",
            Seats = 1,
            CreatedAt = DateTime.UtcNow,
            Class = new EnrollmentClassResponse
            {
                Id = 3,
                Title = "Yoga",
                StartsAt = DateTime.UtcNow.AddHours(2),
                DurationMinutes = 60,
                IsCancelled = false,
                Room = new EnrollmentRoomResponse
                {
                    Id = 1,
                    Name = "Hall A"
                }
            },
            Pass = new EnrollmentPassResponse
            {
                RemainingVisits = 5,
                ValidUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30))
            }
        };
    }
}
