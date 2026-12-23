using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using DataAccessLayer.UnitOfWork;
using Moq;
using WebApi.Idempotency;

namespace WebApi.Tests.Unit;

[TestClass]
public class IdempotencyServiceTests
{
    [TestMethod]
    public async Task ReserveAsync_WhenInserted_ReturnsOwnedReservation()
    {
        var record = NewRecord();
        var repository = new Mock<IIdempotencyRecordRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var now = new DateTimeOffset(2026, 9, 22, 10, 20, 30, TimeSpan.Zero).AddTicks(1_234_567);

        repository
            .Setup(x => x.ReserveAsync(
                record.UserId,
                record.Scope,
                record.Key,
                record.KeyHash,
                record.RequestHash,
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyRecordReservation(record, true));

        unitOfWork.SetupGet(x => x.IdempotencyRecord).Returns(repository.Object);

        var service = new IdempotencyService(unitOfWork.Object, new FixedTimeProvider(now));

        var result = await service.ReserveAsync(
            record.UserId,
            record.Scope,
            record.Key,
            record.KeyHash,
            record.RequestHash);

        Assert.AreEqual(IdempotencyReservationStatus.Owned, result.Status);
        Assert.AreSame(record, result.Record);
        Assert.AreEqual(0, result.StatusCode);
        Assert.IsNull(result.ResponseJson);

        var expectedCreatedAt = now.UtcDateTime.AddTicks(-(now.UtcDateTime.Ticks % 10));

        repository.Verify(
            x => x.ReserveAsync(
                record.UserId,
                record.Scope,
                record.Key,
                record.KeyHash,
                record.RequestHash,
                expectedCreatedAt,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task ReserveAsync_WhenExistingWithSameRequestHash_ReturnsMatch()
    {
        var record = NewRecord();
        record.StatusCode = 201;
        record.ResponseJson = """{"id":1}""";
        var repository = new Mock<IIdempotencyRecordRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();

        repository
            .Setup(x => x.ReserveAsync(
                record.UserId,
                record.Scope,
                record.Key,
                record.KeyHash,
                record.RequestHash,
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyRecordReservation(record, false));

        unitOfWork.SetupGet(x => x.IdempotencyRecord).Returns(repository.Object);

        var service = new IdempotencyService(unitOfWork.Object, TimeProvider.System);

        var result = await service.ReserveAsync(
            record.UserId,
            record.Scope,
            record.Key,
            record.KeyHash,
            record.RequestHash);

        Assert.AreEqual(IdempotencyReservationStatus.Match, result.Status);
        Assert.AreEqual(201, result.StatusCode);
        Assert.AreEqual(record.ResponseJson, result.ResponseJson);
    }

    [TestMethod]
    public async Task ReserveAsync_WhenExistingWithDifferentRequestHash_ReturnsConflict()
    {
        var record = NewRecord();
        record.StatusCode = 201;
        record.ResponseJson = """{"id":1}""";
        var repository = new Mock<IIdempotencyRecordRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var differentRequestHash = "different-hash";

        repository
            .Setup(x => x.ReserveAsync(
                record.UserId,
                record.Scope,
                record.Key,
                record.KeyHash,
                differentRequestHash,
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyRecordReservation(record, false));

        unitOfWork.SetupGet(x => x.IdempotencyRecord).Returns(repository.Object);

        var service = new IdempotencyService(unitOfWork.Object, TimeProvider.System);

        var result = await service.ReserveAsync(
            record.UserId,
            record.Scope,
            record.Key,
            record.KeyHash,
            differentRequestHash);

        Assert.AreEqual(IdempotencyReservationStatus.Conflict, result.Status);
    }

    [TestMethod]
    public async Task CompleteAsync_UpdatesRecordAndSavesChanges()
    {
        var record = NewRecord();
        var unitOfWork = new Mock<IUnitOfWork>();

        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = new IdempotencyService(unitOfWork.Object, TimeProvider.System);

        await service.CompleteAsync(record, 201, """{"id":7}""");

        Assert.AreEqual(201, record.StatusCode);
        Assert.AreEqual("""{"id":7}""", record.ResponseJson);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public void ComputeHashes_AreDeterministicSha256Hex()
    {
        var service = new IdempotencyService(Mock.Of<IUnitOfWork>(), TimeProvider.System);

        var first = service.ComputeKeyHash("same");
        var second = service.ComputeKeyHash("same");
        var other = service.ComputeKeyHash("other");

        Assert.AreEqual(64, first.Length);
        Assert.AreEqual(first, second);
        Assert.AreNotEqual(first, other);

        Assert.AreEqual(
            service.ComputeRequestHash("1:2"),
            service.ComputeRequestHash("1:2"));
        Assert.AreNotEqual(
            service.ComputeRequestHash("1:2"),
            service.ComputeRequestHash("1:3"));
    }

    private static IdempotencyRecord NewRecord()
    {
        return new IdempotencyRecord
        {
            Id = 7,
            UserId = 42,
            Scope = "test-scope",
            Key = "test-key",
            KeyHash = "key-hash",
            RequestHash = "request-hash",
            StatusCode = 0,
            ResponseJson = string.Empty,
            CreatedAt = DateTime.UtcNow
        };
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
