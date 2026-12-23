using DataAccessLayer.Entities;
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
    public async Task AnalyticsRepository_GetLoadAsync_AggregatesAndFiltersByRoom()
    {
        var user = await TestData.CreateUserAsync();
        var roomOne = await TestData.CreateRoomAsync("Analytics room one");
        var roomTwo = await TestData.CreateRoomAsync("Analytics room two");
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(60);
        var startsAt = day.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);

        var firstClass = await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: startsAt,
            capacity: 5);
        await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: startsAt.AddHours(1),
            capacity: 4);
        await TestData.CreateClassAsync(
            roomId: roomTwo,
            startsAt: startsAt.AddHours(2),
            capacity: 3);
        await TestData.CreateClassAsync(
            roomId: roomTwo,
            startsAt: startsAt.AddHours(3),
            capacity: 7,
            isCancelled: true);

        await TestData.CreateEnrollmentAsync(user.Id, firstClass.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(
            user.Id,
            firstClass.Id,
            seats: 3,
            status: EnrollmentStatuses.Cancelled);

        var allRows = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Analytics.GetLoadAsync(day, day, null));

        Assert.AreEqual(2, allRows.Count);
        Assert.AreEqual(roomOne, allRows[0].RoomId);
        Assert.AreEqual("Analytics room one", allRows[0].RoomName);
        Assert.AreEqual(day, allRows[0].Date);
        Assert.AreEqual(2, allRows[0].ClassesCount);
        Assert.AreEqual(9, allRows[0].TotalCapacity);
        Assert.AreEqual(2, allRows[0].BookedSeats);
        Assert.AreEqual(roomTwo, allRows[1].RoomId);
        Assert.AreEqual(1, allRows[1].ClassesCount);
        Assert.AreEqual(3, allRows[1].TotalCapacity);
        Assert.AreEqual(0, allRows[1].BookedSeats);

        var roomRows = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Analytics.GetLoadAsync(day, day, roomOne));

        Assert.AreEqual(1, roomRows.Count);
        Assert.AreEqual(roomOne, roomRows[0].RoomId);
        Assert.AreEqual(2, roomRows[0].ClassesCount);

        var missingRoomRows = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Analytics.GetLoadAsync(day, day, 9_999_999_999L));

        Assert.AreEqual(0, missingRoomRows.Count);
    }

    [TestMethod]
    public async Task WaitlistRepository_GetForUpdateAsync_ReturnsEntry()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var entry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);

        var found = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetForUpdateAsync(entry.Id));

        Assert.IsNotNull(found);
        Assert.AreEqual(entry.Id, found!.Id);
        Assert.AreEqual(user.Id, found.UserId);

        var missing = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetForUpdateAsync(9_999_999_999L));

        Assert.IsNull(missing);
    }

    [TestMethod]
    public async Task WaitlistRepository_GetWaitingAsync_ReturnsOnlyMatchingWaitingEntry()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var otherClass = await TestData.CreateClassAsync();

        var expected = await TestData.CreateWaitlistEntryAsync(firstUser.Id, scheduledClass.Id);
        await TestData.CreateWaitlistEntryAsync(
            secondUser.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Cancelled);
        await TestData.CreateWaitlistEntryAsync(firstUser.Id, otherClass.Id);

        var found = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingAsync(firstUser.Id, scheduledClass.Id));

        Assert.IsNotNull(found);
        Assert.AreEqual(expected.Id, found!.Id);
        Assert.AreEqual(WaitlistStatuses.Waiting, found.Status);

        var cancelled = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingAsync(secondUser.Id, scheduledClass.Id));

        Assert.IsNull(cancelled);
    }

    [TestMethod]
    public async Task WaitlistRepository_GetWaitingPositionAsync_CountsEarlierWaitingByCreatedAtAndId()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var thirdUser = await TestData.CreateUserAsync();
        var cancelledUser = await TestData.CreateUserAsync();
        var otherClassUser = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var otherClass = await TestData.CreateClassAsync();
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        var firstEntry = await TestData.CreateWaitlistEntryAsync(
            firstUser.Id,
            scheduledClass.Id,
            createdAt: baseTime);
        var secondEntry = await TestData.CreateWaitlistEntryAsync(
            secondUser.Id,
            scheduledClass.Id,
            createdAt: baseTime);
        var thirdEntry = await TestData.CreateWaitlistEntryAsync(
            thirdUser.Id,
            scheduledClass.Id,
            createdAt: baseTime.AddMinutes(1));
        await TestData.CreateWaitlistEntryAsync(
            cancelledUser.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Cancelled,
            createdAt: baseTime.AddMinutes(-1));
        await TestData.CreateWaitlistEntryAsync(
            otherClassUser.Id,
            otherClass.Id,
            createdAt: baseTime.AddMinutes(-1));

        var firstPosition = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingPositionAsync(
                scheduledClass.Id,
                firstEntry.CreatedAt,
                firstEntry.Id));
        var secondPosition = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingPositionAsync(
                scheduledClass.Id,
                secondEntry.CreatedAt,
                secondEntry.Id));
        var thirdPosition = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingPositionAsync(
                scheduledClass.Id,
                thirdEntry.CreatedAt,
                thirdEntry.Id));

        Assert.AreEqual(1, firstPosition);
        Assert.AreEqual(2, secondPosition);
        Assert.AreEqual(3, thirdPosition);
    }

    [TestMethod]
    public async Task ClassRepository_GetSchedulePageAsync_FiltersCancelledAndAggregates()
    {
        var user = await TestData.CreateUserAsync();
        var otherUser = await TestData.CreateUserAsync();
        var roomId = await TestData.CreateRoomAsync("Schedule repo room");
        var otherRoomId = await TestData.CreateRoomAsync("Schedule repo other room");
        var baseTime = DateTime.UtcNow.Date.AddDays(50);

        var included = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(2),
            capacity: 10);
        await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(1),
            isCancelled: true);
        await TestData.CreateClassAsync(
            roomId: otherRoomId,
            startsAt: baseTime.AddHours(2).AddMinutes(30));
        await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(5));

        await TestData.CreateEnrollmentAsync(otherUser.Id, included.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(user.Id, included.Id, seats: 1);
        await TestData.CreateEnrollmentAsync(
            user.Id,
            included.Id,
            seats: 4,
            status: EnrollmentStatuses.Cancelled);

        var rows = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Class.GetSchedulePageAsync(
                user.Id,
                baseTime.AddHours(1),
                baseTime.AddHours(4),
                roomId,
                null,
                null,
                10));

        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual(included.Id, rows[0].ClassId);
        Assert.AreEqual("Schedule repo room", rows[0].RoomName);
        Assert.AreEqual(10, rows[0].Capacity);
        Assert.AreEqual(3, rows[0].ActiveSeats);
        Assert.AreEqual(1, rows[0].MySeats);

        var afterCursor = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Class.GetSchedulePageAsync(
                user.Id,
                baseTime.AddHours(1),
                baseTime.AddHours(4),
                roomId,
                rows[0].StartsAt,
                rows[0].ClassId,
                10));

        Assert.AreEqual(0, afterCursor.Count);
    }

    [TestMethod]
    public async Task EnrollmentRepository_GetCardAsync_LoadsRoomAndCancelledClass()
    {
        var roomId = await TestData.CreateRoomAsync("Card room");
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(
            roomId: roomId,
            isCancelled: true,
            title: "Cancelled card class");
        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: 2);

        var result = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Enrollment.GetCardAsync(enrollment.Id));

        Assert.IsNotNull(result);
        Assert.AreEqual(enrollment.Id, result!.Id);
        Assert.IsNotNull(result.Class);
        Assert.AreEqual(scheduledClass.Id, result.Class.Id);
        Assert.IsTrue(result.Class.IsCancelled);
        Assert.IsNotNull(result.Class.Room);
        Assert.AreEqual(roomId, result.Class.Room.Id);
        Assert.AreEqual("Card room", result.Class.Room.Name);

        var missing = await TestApp.WithUnitOfWorkAsync(async unitOfWork =>
            await unitOfWork.Enrollment.GetCardAsync(9_999_999_999L));

        Assert.IsNull(missing);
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

    [TestMethod]
    public async Task WaitlistRepository_GetWaitingForUpdateAsync_ReturnsOnlyWaitingInOrder()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var cancelledUser = await TestData.CreateUserAsync();
        var convertedUser = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var otherClass = await TestData.CreateClassAsync(capacity: 10);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        await TestData.CreateWaitlistEntryAsync(
            firstUser.Id,
            scheduledClass.Id,
            seats: 2,
            createdAt: baseTime.AddMinutes(2));
        await TestData.CreateWaitlistEntryAsync(
            secondUser.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime.AddMinutes(1));
        await TestData.CreateWaitlistEntryAsync(
            cancelledUser.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Cancelled);
        await TestData.CreateWaitlistEntryAsync(
            convertedUser.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Converted);
        await TestData.CreateWaitlistEntryAsync(
            firstUser.Id,
            otherClass.Id);

        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Waitlist.GetWaitingForUpdateAsync(scheduledClass.Id));

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(secondUser.Id, result[0].UserId);
        Assert.AreEqual(firstUser.Id, result[1].UserId);
        Assert.IsTrue(result.All(x => x.Status == WaitlistStatuses.Waiting));
    }

    [TestMethod]
    public async Task PassRepository_GetByUsersForUpdateAsync_ReturnsRequestedPassesOrdered()
    {
        var firstUser = await TestData.CreateUserAsync(remainingVisits: 3);
        var secondUser = await TestData.CreateUserAsync(remainingVisits: 4);
        var thirdUser = await TestData.CreateUserAsync(remainingVisits: 5);

        var result = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Pass.GetByUsersForUpdateAsync(
                new[] { thirdUser.Id, firstUser.Id, firstUser.Id }));

        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(firstUser.Id, result[0].UserId);
        Assert.AreEqual(thirdUser.Id, result[1].UserId);
        Assert.AreEqual(3, result[0].RemainingVisits);
        Assert.AreEqual(5, result[1].RemainingVisits);
        Assert.IsFalse(result.Any(x => x.UserId == secondUser.Id));

        var empty = await TestApp.WithTransactionAsync(async unitOfWork =>
            await unitOfWork.Pass.GetByUsersForUpdateAsync(Array.Empty<long>()));

        Assert.AreEqual(0, empty.Count);
    }

    private static DateTime TruncateUtcNow()
    {
        var value = DateTime.UtcNow;

        return new DateTime(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
    }
}
