using System.Net;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class WaitlistConversionTests
{
    [TestMethod]
    public async Task Cancel_ConvertsFittingWaitingEntry()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 1);
        var otherUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var waitingUser = await TestData.CreateUserAsync(remainingVisits: 3);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, scheduledClass.Id, seats: 1);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 1);
        var waitlistEntry = await TestData.CreateWaitlistEntryAsync(waitingUser.Id, scheduledClass.Id, seats: 1);

        var client = await TestApp.CreateAuthorizedClientAsync(canceller);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        Assert.AreEqual(1, json.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(2, await TestData.GetPassRemainingVisitsAsync(canceller.PassId));

        var storedEntry = await TestData.FindWaitlistEntryAsync(waitlistEntry.Id);
        Assert.AreEqual(WaitlistStatuses.Converted, storedEntry!.Status);
        Assert.AreEqual(2, await TestData.GetPassRemainingVisitsAsync(waitingUser.PassId));

        var converted = await TestData.GetUserClassEnrollmentsAsync(waitingUser.Id, scheduledClass.Id);
        Assert.AreEqual(1, converted.Count);
        Assert.AreEqual(EnrollmentStatuses.Active, converted[0].Status);
        Assert.AreEqual(1, converted[0].Seats);
        Assert.AreEqual(2, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_ConvertsMultipleWaitingEntriesInQueueOrder()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 0);
        var otherUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var firstWaiting = await TestData.CreateUserAsync(remainingVisits: 10);
        var secondWaiting = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 4);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, scheduledClass.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 2);
        var firstEntry = await TestData.CreateWaitlistEntryAsync(
            firstWaiting.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime);
        var secondEntry = await TestData.CreateWaitlistEntryAsync(
            secondWaiting.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime.AddMinutes(1));

        var client = await TestApp.CreateAuthorizedClientAsync(canceller);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(2, (await TestHttp.ReadJsonAsync(response)).GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(firstEntry.Id))!.Status);
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(secondEntry.Id))!.Status);
        Assert.AreEqual(9, await TestData.GetPassRemainingVisitsAsync(firstWaiting.PassId));
        Assert.AreEqual(9, await TestData.GetPassRemainingVisitsAsync(secondWaiting.PassId));
        Assert.AreEqual(4, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_SkipsEntryThatDoesNotFitAndConvertsNext()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 1);
        var otherUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var bigWaiting = await TestData.CreateUserAsync(remainingVisits: 10);
        var smallWaiting = await TestData.CreateUserAsync(remainingVisits: 10);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, scheduledClass.Id, seats: 1);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 2);
        var bigEntry = await TestData.CreateWaitlistEntryAsync(
            bigWaiting.Id,
            scheduledClass.Id,
            seats: 2,
            createdAt: baseTime);
        var smallEntry = await TestData.CreateWaitlistEntryAsync(
            smallWaiting.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime.AddMinutes(1));

        var client = await TestApp.CreateAuthorizedClientAsync(canceller);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(bigEntry.Id))!.Status);
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(smallEntry.Id))!.Status);
        Assert.AreEqual(10, await TestData.GetPassRemainingVisitsAsync(bigWaiting.PassId));
        Assert.AreEqual(9, await TestData.GetPassRemainingVisitsAsync(smallWaiting.PassId));
        Assert.AreEqual(3, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_SkipsEntriesWithoutVisitsOrWithExpiredPassAndConvertsNext()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 1);
        var otherUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var poor = await TestData.CreateUserAsync(remainingVisits: 0);
        var expired = await TestData.CreateUserAsync(
            remainingVisits: 5,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        var good = await TestData.CreateUserAsync(remainingVisits: 2);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, scheduledClass.Id, seats: 1);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 1);
        var poorEntry = await TestData.CreateWaitlistEntryAsync(
            poor.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime);
        var expiredEntry = await TestData.CreateWaitlistEntryAsync(
            expired.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime.AddMinutes(1));
        var goodEntry = await TestData.CreateWaitlistEntryAsync(
            good.Id,
            scheduledClass.Id,
            seats: 1,
            createdAt: baseTime.AddMinutes(2));

        var client = await TestApp.CreateAuthorizedClientAsync(canceller);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(poorEntry.Id))!.Status);
        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(expiredEntry.Id))!.Status);
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(goodEntry.Id))!.Status);
        Assert.AreEqual(0, await TestData.GetPassRemainingVisitsAsync(poor.PassId));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(expired.PassId));
        Assert.AreEqual(1, await TestData.GetPassRemainingVisitsAsync(good.PassId));
        Assert.AreEqual(2, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_OnClubCancelledClass_DoesNotConvertWaitlist()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 2);
        var waitingUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(
            startsAt: DateTime.UtcNow.AddHours(-1),
            capacity: 1,
            isCancelled: true);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, scheduledClass.Id, seats: 1);
        var entry = await TestData.CreateWaitlistEntryAsync(waitingUser.Id, scheduledClass.Id, seats: 1);

        var client = await TestApp.CreateAuthorizedClientAsync(canceller);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(1, (await TestHttp.ReadJsonAsync(response)).GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(entry.Id))!.Status);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(waitingUser.PassId));
        Assert.AreEqual(0, (await TestData.GetUserClassEnrollmentsAsync(waitingUser.Id, scheduledClass.Id)).Count);
        Assert.AreEqual(0, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task ChangeSeats_Decrease_ConvertsWaitingEntry()
    {
        var owner = await TestData.CreateUserAsync(remainingVisits: 2);
        var waitingUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        var enrollment = await TestData.CreateEnrollmentAsync(owner.Id, scheduledClass.Id, seats: 3);
        var entry = await TestData.CreateWaitlistEntryAsync(waitingUser.Id, scheduledClass.Id, seats: 1);

        var client = await TestApp.CreateAuthorizedClientAsync(owner);

        using var response = await TestHttp.PostSeatsAsync(client, enrollment.Id.ToString(), new { seats = 2 });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(3, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(entry.Id))!.Status);
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(waitingUser.PassId));
        Assert.AreEqual(3, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
        Assert.AreEqual(1, (await TestData.GetUserClassEnrollmentsAsync(waitingUser.Id, scheduledClass.Id)).Count);
    }

    [TestMethod]
    public async Task Cancel_ParallelWithEnrollmentOnOtherClass_NeverOverdrawsPass()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 5);
        var waitingUser = await TestData.CreateUserAsync(remainingVisits: 2);
        var waitingClass = await TestData.CreateClassAsync(capacity: 1);
        var otherClass = await TestData.CreateClassAsync(capacity: 5);

        var enrollment = await TestData.CreateEnrollmentAsync(canceller.Id, waitingClass.Id, seats: 1);
        var entry = await TestData.CreateWaitlistEntryAsync(waitingUser.Id, waitingClass.Id, seats: 1);

        var cancelClient = await TestApp.CreateAuthorizedClientAsync(canceller);
        var waitingClient = await TestApp.CreateAuthorizedClientAsync(waitingUser);

        var cancelTask = TestHttp.PostCancelAsync(cancelClient, enrollment.Id.ToString());
        var createTask = TestHttp.PostEnrollmentAsync(
            waitingClient,
            new { classId = otherClass.Id, seats = 2 },
            Guid.NewGuid().ToString("N"));

        var results = await Task.WhenAll(cancelTask, createTask);
        var cancelResponse = results[0];
        var createResponse = results[1];

        try
        {
            Assert.AreEqual(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.AreEqual(1, (await TestHttp.ReadJsonAsync(cancelResponse)).GetProperty("refundedVisits").GetInt32());

            var remaining = await TestData.GetPassRemainingVisitsAsync(waitingUser.PassId);
            Assert.IsTrue(remaining >= 0);

            var storedEntry = await TestData.FindWaitlistEntryAsync(entry.Id);
            Assert.IsNotNull(storedEntry);

            var waitingEnrollments = await TestData.GetUserClassEnrollmentsAsync(waitingUser.Id, waitingClass.Id);
            var otherEnrollments = await TestData.GetUserClassEnrollmentsAsync(waitingUser.Id, otherClass.Id);

            if (createResponse.StatusCode == HttpStatusCode.Created)
            {
                Assert.AreEqual(WaitlistStatuses.Waiting, storedEntry!.Status);
                Assert.AreEqual(0, waitingEnrollments.Count);
                Assert.AreEqual(1, otherEnrollments.Count);
                Assert.AreEqual(2, otherEnrollments[0].Seats);
                Assert.AreEqual(0, remaining);
            }
            else
            {
                await TestHttp.AssertProblemAsync(createResponse, StatusCodes.Status409Conflict, "pass-exhausted");
                Assert.AreEqual(WaitlistStatuses.Converted, storedEntry!.Status);
                Assert.AreEqual(1, waitingEnrollments.Count);
                Assert.AreEqual(1, waitingEnrollments[0].Seats);
                Assert.AreEqual(0, otherEnrollments.Count);
                Assert.AreEqual(1, remaining);
            }
        }
        finally
        {
            cancelResponse.Dispose();
            createResponse.Dispose();
        }
    }
}
