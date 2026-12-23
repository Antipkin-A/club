using System.Net;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class WaitlistCancelTests
{
    [TestMethod]
    public async Task CancelWaitlist_WhenWaiting_Returns200AndPersistsCancelled()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var entry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistCancelAsync(client, entry.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "status");
        Assert.AreEqual(entry.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual(WaitlistStatuses.Cancelled, json.GetProperty("status").GetString());

        var stored = await TestData.FindWaitlistEntryAsync(entry.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(WaitlistStatuses.Cancelled, stored!.Status);
        Assert.IsNotNull(stored.CancelledAt);
        Assert.AreEqual(0, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task CancelWaitlist_RepeatedCallReturnsSameResultWithoutChanges()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var entry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var first = await TestHttp.PostWaitlistCancelAsync(client, entry.Id.ToString());
        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        var firstJson = await TestHttp.ReadJsonAsync(first);
        var cancelledAt = (await TestData.FindWaitlistEntryAsync(entry.Id))!.CancelledAt;

        using var second = await TestHttp.PostWaitlistCancelAsync(client, entry.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);
        var secondJson = await TestHttp.ReadJsonAsync(second);
        Assert.AreEqual(firstJson.GetRawText(), secondJson.GetRawText());
        Assert.AreEqual(cancelledAt, (await TestData.FindWaitlistEntryAsync(entry.Id))!.CancelledAt);
    }

    [TestMethod]
    public async Task CancelWaitlist_CancelledEntryDoesNotGetSeatWhenFreedLater()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var holder = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        var holderEnrollment = await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var entry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);
        var userClient = await TestApp.CreateAuthorizedClientAsync(user);
        var holderClient = await TestApp.CreateAuthorizedClientAsync(holder);

        using (var cancelWaitlist = await TestHttp.PostWaitlistCancelAsync(userClient, entry.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, cancelWaitlist.StatusCode);
        }

        using (var cancelEnrollment = await TestHttp.PostCancelAsync(holderClient, holderEnrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, cancelEnrollment.StatusCode);
        }

        Assert.AreEqual(WaitlistStatuses.Cancelled, (await TestData.FindWaitlistEntryAsync(entry.Id))!.Status);
        Assert.AreEqual(0, (await TestData.GetUserClassEnrollmentsAsync(user.Id, scheduledClass.Id)).Count);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task CancelWaitlist_FollowingParticipantsMoveUp()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var thirdUser = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(firstUser);
        var thirdClient = await TestApp.CreateAuthorizedClientAsync(thirdUser);

        long firstEntryId;
        using (var firstJoin = await TestHttp.PostWaitlistAsync(
            firstClient,
            new { classId = scheduledClass.Id, seats = 1 },
            Guid.NewGuid().ToString("N")))
        {
            Assert.AreEqual(HttpStatusCode.Created, firstJoin.StatusCode);
            firstEntryId = (await TestHttp.ReadJsonAsync(firstJoin)).GetProperty("id").GetInt64();
        }

        using (var secondJoin = await TestHttp.PostWaitlistAsync(
            await TestApp.CreateAuthorizedClientAsync(secondUser),
            new { classId = scheduledClass.Id, seats = 1 },
            Guid.NewGuid().ToString("N")))
        {
            Assert.AreEqual(HttpStatusCode.Created, secondJoin.StatusCode);
            Assert.AreEqual(2, (await TestHttp.ReadJsonAsync(secondJoin)).GetProperty("position").GetInt32());
        }

        using (var cancel = await TestHttp.PostWaitlistCancelAsync(firstClient, firstEntryId.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        }

        using var thirdJoin = await TestHttp.PostWaitlistAsync(
            thirdClient,
            new { classId = scheduledClass.Id, seats = 1 },
            Guid.NewGuid().ToString("N"));

        Assert.AreEqual(HttpStatusCode.Created, thirdJoin.StatusCode);
        Assert.AreEqual(2, (await TestHttp.ReadJsonAsync(thirdJoin)).GetProperty("position").GetInt32());
    }

    [TestMethod]
    public async Task CancelWaitlist_WhenMissingOrForeignOrConverted_Returns404()
    {
        var user = await TestData.CreateUserAsync();
        var attacker = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var waitingEntry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);
        var convertedEntry = await TestData.CreateWaitlistEntryAsync(
            user.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Converted);
        var client = await TestApp.CreateAuthorizedClientAsync(attacker);

        using var missing = await TestHttp.PostWaitlistCancelAsync(client, "9999999999");
        using var foreign = await TestHttp.PostWaitlistCancelAsync(client, waitingEntry.Id.ToString());
        using var converted = await TestHttp.PostWaitlistCancelAsync(client, convertedEntry.Id.ToString());

        await TestHttp.AssertProblemAsync(missing, StatusCodes.Status404NotFound);
        await TestHttp.AssertProblemAsync(foreign, StatusCodes.Status404NotFound);
        await TestHttp.AssertProblemAsync(converted, StatusCodes.Status404NotFound);

        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(waitingEntry.Id))!.Status);
        Assert.AreEqual(WaitlistStatuses.Converted, (await TestData.FindWaitlistEntryAsync(convertedEntry.Id))!.Status);
    }

    [TestMethod]
    public async Task CancelWaitlist_WithNonNumericId_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistCancelAsync(client, "abc");

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
    }

    [TestMethod]
    public async Task CancelWaitlist_WithoutToken_Returns401()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var entry = await TestData.CreateWaitlistEntryAsync(user.Id, scheduledClass.Id);
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.PostWaitlistCancelAsync(client, entry.Id.ToString());

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(WaitlistStatuses.Waiting, (await TestData.FindWaitlistEntryAsync(entry.Id))!.Status);
    }
}
