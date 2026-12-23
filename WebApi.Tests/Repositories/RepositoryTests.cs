using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Repositories;

[TestClass]
public class RepositoryTests
{
    [TestMethod]
    public async Task ClassRepository_GetForUpdateAsync_ReturnsCancelledClass()
    {
        var scheduledClass = await TestData.CreateClassAsync(isCancelled: true);

        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Class.GetForUpdateAsync(scheduledClass.Id));

        Assert.IsNotNull(result);
        Assert.AreEqual(scheduledClass.Id, result!.Id);
        Assert.IsTrue(result.IsCancelled);
    }

    [TestMethod]
    public async Task ClassRepository_GetForUpdateAsync_ReturnsNullWhenMissing()
    {
        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Class.GetForUpdateAsync(9_999_999_999L));

        Assert.IsNull(result);
    }

    [TestMethod]
    public async Task PassRepository_GetByUserForUpdateAsync_ReturnsPass()
    {
        var validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(15));
        var user = await TestData.CreateUserAsync(remainingVisits: 7, validUntil: validUntil);

        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Pass.GetByUserForUpdateAsync(user.Id));

        Assert.IsNotNull(result);
        Assert.AreEqual(user.PassId, result!.Id);
        Assert.AreEqual(7, result.RemainingVisits);
        Assert.AreEqual(validUntil, result.ValidUntil);
    }

    [TestMethod]
    public async Task PassRepository_GetByUserForUpdateAsync_ReturnsNullWhenMissing()
    {
        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Pass.GetByUserForUpdateAsync(9_999_999_999L));

        Assert.IsNull(result);
    }

    [TestMethod]
    public async Task EnrollmentRepository_GetActiveSeatsAsync_SumsOnlyActiveEnrollmentsOfClass()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 20);
        var otherClass = await TestData.CreateClassAsync(capacity: 20);

        await TestData.CreateEnrollmentAsync(firstUser.Id, scheduledClass.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(secondUser.Id, scheduledClass.Id, seats: 3);
        await TestData.CreateEnrollmentAsync(
            firstUser.Id,
            scheduledClass.Id,
            seats: 5,
            status: EnrollmentStatuses.Cancelled);
        await TestData.CreateEnrollmentAsync(firstUser.Id, otherClass.Id, seats: 4);

        var activeSeats = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id));

        Assert.AreEqual(5, activeSeats);
    }

    [TestMethod]
    public async Task EnrollmentRepository_GetAsNoTrackingAsync_ReturnsDetachedEntity()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: 2);

        await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
        {
            var result = await unitOfWork.Enrollment.GetAsNoTrackingAsync(enrollment.Id);

            Assert.IsNotNull(result);
            Assert.AreEqual(enrollment.Id, result!.Id);
            Assert.AreEqual(2, result.Seats);
            Assert.AreEqual(EntityState.Detached, unitOfWork.DbContext.Entry(result).State);
        });
    }

    [TestMethod]
    public async Task EnrollmentRepository_GetForUpdateAsync_ReturnsEnrollment()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: 3);

        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Enrollment.GetForUpdateAsync(enrollment.Id));

        Assert.IsNotNull(result);
        Assert.AreEqual(enrollment.Id, result!.Id);
        Assert.AreEqual(user.Id, result.UserId);
        Assert.AreEqual(scheduledClass.Id, result.ClassId);
        Assert.AreEqual(3, result.Seats);
        Assert.AreEqual(EnrollmentStatuses.Active, result.Status);
    }

    [TestMethod]
    public async Task EnrollmentRepository_GetForUpdateAsync_ReturnsNullWhenMissing()
    {
        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Enrollment.GetForUpdateAsync(9_999_999_999L));

        Assert.IsNull(result);
    }

    [TestMethod]
    public async Task IdempotencyRecordRepository_ReserveAsync_InsertsPendingRecord()
    {
        var user = await TestData.CreateUserAsync();
        var key = Guid.NewGuid().ToString("N");
        var keyHash = Guid.NewGuid().ToString("N");
        var requestHash = Guid.NewGuid().ToString("N");
        var createdAt = TruncateUtcNow();

        var reservation = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                user.Id,
                "test-scope",
                key,
                keyHash,
                requestHash,
                createdAt));

        Assert.IsTrue(reservation.Inserted);
        Assert.AreEqual(user.Id, reservation.Record.UserId);
        Assert.AreEqual("test-scope", reservation.Record.Scope);
        Assert.AreEqual(key, reservation.Record.Key);
        Assert.AreEqual(keyHash, reservation.Record.KeyHash);
        Assert.AreEqual(requestHash, reservation.Record.RequestHash);
        Assert.AreEqual(0, reservation.Record.StatusCode);
        Assert.AreEqual(string.Empty, reservation.Record.ResponseJson);
        Assert.AreEqual(createdAt, reservation.Record.CreatedAt);
    }

    [TestMethod]
    public async Task IdempotencyRecordRepository_ReserveAsync_ReturnsExistingRecordOnRepeat()
    {
        var user = await TestData.CreateUserAsync();
        var key = Guid.NewGuid().ToString("N");
        var keyHash = Guid.NewGuid().ToString("N");
        var requestHash = Guid.NewGuid().ToString("N");
        var createdAt = TruncateUtcNow();

        var first = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                user.Id,
                "test-scope",
                key,
                keyHash,
                requestHash,
                createdAt));

        var second = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                user.Id,
                "test-scope",
                key,
                keyHash,
                requestHash,
                createdAt));

        Assert.IsTrue(first.Inserted);
        Assert.IsFalse(second.Inserted);
        Assert.AreEqual(first.Record.Id, second.Record.Id);
        Assert.AreEqual(requestHash, second.Record.RequestHash);
    }

    [TestMethod]
    public async Task IdempotencyRecordRepository_ReserveAsync_SeparatesScopesAndUsers()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var key = Guid.NewGuid().ToString("N");
        var keyHash = Guid.NewGuid().ToString("N");
        var requestHash = Guid.NewGuid().ToString("N");
        var createdAt = TruncateUtcNow();

        var first = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                firstUser.Id,
                "scope-a",
                key,
                keyHash,
                requestHash,
                createdAt));

        var otherScope = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                firstUser.Id,
                "scope-b",
                key,
                keyHash,
                requestHash,
                createdAt));

        var otherUser = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                secondUser.Id,
                "scope-a",
                key,
                keyHash,
                requestHash,
                createdAt));

        Assert.IsTrue(first.Inserted);
        Assert.IsTrue(otherScope.Inserted);
        Assert.IsTrue(otherUser.Inserted);
        Assert.AreNotEqual(first.Record.Id, otherScope.Record.Id);
        Assert.AreNotEqual(first.Record.Id, otherUser.Record.Id);
    }

    [TestMethod]
    public async Task IdempotencyRecordRepository_ReserveAsync_ConcurrentSameKeyWaitsForFirstTransaction()
    {
        var user = await TestData.CreateUserAsync();
        var key = Guid.NewGuid().ToString("N");
        var keyHash = Guid.NewGuid().ToString("N");
        var requestHash = Guid.NewGuid().ToString("N");
        var createdAt = TruncateUtcNow();

        var firstInserted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstTask = TestApp.WithTransactionAsync(async unitOfWork =>
        {
            var reservation = await unitOfWork.IdempotencyRecord.ReserveAsync(
                user.Id,
                "test-scope",
                key,
                keyHash,
                requestHash,
                createdAt);

            firstInserted.SetResult(reservation.Inserted);

            await releaseFirst.Task;

            return reservation.Record.Id;
        });

        Assert.IsTrue(await firstInserted.Task);

        var secondTask = TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.IdempotencyRecord.ReserveAsync(
                user.Id,
                "test-scope",
                key,
                keyHash,
                requestHash,
                createdAt));

        await Task.Delay(200);
        Assert.IsFalse(secondTask.IsCompleted);

        releaseFirst.SetResult(true);

        var firstId = await firstTask;
        var second = await secondTask;

        Assert.IsFalse(second.Inserted);
        Assert.AreEqual(firstId, second.Record.Id);
    }

    private static DateTime TruncateUtcNow()
    {
        var value = DateTime.UtcNow;

        return new DateTime(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
    }
}
