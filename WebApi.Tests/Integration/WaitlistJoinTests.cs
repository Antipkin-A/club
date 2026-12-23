using System.Globalization;
using System.Net;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class WaitlistJoinTests
{
    [TestMethod]
    public async Task Join_WhenClassFull_Returns201WithExactContractAndPersistsWaitingEntry()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "classId", "seats", "position", "createdAt");
        Assert.AreEqual(scheduledClass.Id, json.GetProperty("classId").GetInt64());
        Assert.AreEqual(1, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(1, json.GetProperty("position").GetInt32());
        var createdAtText = json.GetProperty("createdAt").GetString();
        Assert.IsNotNull(createdAtText);
        Assert.IsTrue(createdAtText.EndsWith("Z", StringComparison.Ordinal));

        var stored = await TestData.FindWaitlistEntryAsync(json.GetProperty("id").GetInt64());
        Assert.IsNotNull(stored);
        Assert.AreEqual(user.Id, stored!.UserId);
        Assert.AreEqual(scheduledClass.Id, stored.ClassId);
        Assert.AreEqual(1, stored.Seats);
        Assert.AreEqual(WaitlistStatuses.Waiting, stored.Status);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
        Assert.AreEqual(0, (await TestData.GetUserClassEnrollmentsAsync(user.Id, scheduledClass.Id)).Count);
    }

    [TestMethod]
    public async Task Join_WhenFreeSeatsLessThanRequested_IsAllowed()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.AreEqual(1, (await TestHttp.ReadJsonAsync(response)).GetProperty("position").GetInt32());
    }

    [TestMethod]
    public async Task Join_WithExistingActiveEnrollment_IsAllowed()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
    }

    [TestMethod]
    public async Task Join_PositionCountsOnlyEarlierWaitingEntries()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync();
        var cancelledUser = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);

        await TestData.CreateWaitlistEntryAsync(firstUser.Id, scheduledClass.Id, createdAt: baseTime);
        await TestData.CreateWaitlistEntryAsync(secondUser.Id, scheduledClass.Id, createdAt: baseTime.AddMinutes(1));
        await TestData.CreateWaitlistEntryAsync(
            cancelledUser.Id,
            scheduledClass.Id,
            status: WaitlistStatuses.Cancelled,
            createdAt: baseTime.AddMinutes(-5));

        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.AreEqual(3, (await TestHttp.ReadJsonAsync(response)).GetProperty("position").GetInt32());
    }

    [TestMethod]
    public async Task Join_WithMissingOrBlankIdempotencyKey_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        foreach (var key in new string?[] { null, string.Empty, "   ", "\t" })
        {
            using var response = await TestHttp.PostWaitlistAsync(
                client,
                new { classId = scheduledClass.Id, seats = 1 },
                key);

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }

        Assert.AreEqual(0, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Join_WithInvalidBody_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        var bodies = new[]
        {
            string.Empty,
            "{",
            "null",
            "{}",
            "{\"classId\":" + scheduledClass.Id + "}",
            "{\"classId\":" + scheduledClass.Id + ",\"seats\":0}",
            "{\"classId\":" + scheduledClass.Id + ",\"seats\":-1}",
            "{\"classId\":" + scheduledClass.Id + ",\"seats\":\"abc\"}",
            "{\"classId\":\"abc\",\"seats\":1}"
        };

        foreach (var body in bodies)
        {
            using var response = await TestHttp.PostWaitlistRawAsync(
                client,
                TestHttp.RawJsonContent(body),
                NewKey());

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }

        Assert.AreEqual(0, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Join_IgnoresUnknownBodyFields()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var body = "{\"classId\":" + scheduledClass.Id + ",\"seats\":1,\"unknown\":true}";

        using var response = await TestHttp.PostWaitlistRawAsync(
            client,
            TestHttp.RawJsonContent(body),
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "classId", "seats", "position", "createdAt");
    }

    [TestMethod]
    public async Task Join_WhenClassNotFound_Returns404()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = 9_999_999_999L, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status404NotFound);
    }

    [TestMethod]
    public async Task Join_WhenSeatsAvailable_Returns409SeatsAvailable()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "seats-available");
        Assert.AreEqual(0, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Join_WhenAlreadyWaiting_Returns409AlreadyWaiting()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using (var first = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey()))
        {
            Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        }

        using var second = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(second, StatusCodes.Status409Conflict, "already-waiting");
        Assert.AreEqual(1, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Join_WhenClassStartedOrCancelled_Returns409()
    {
        var user = await TestData.CreateUserAsync();
        var startedClass = await TestData.CreateClassAsync(
            startsAt: DateTime.UtcNow.AddMinutes(-1),
            capacity: 5);
        var cancelledClass = await TestData.CreateClassAsync(isCancelled: true, capacity: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var started = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = startedClass.Id, seats = 1 },
            NewKey());
        using var cancelled = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = cancelledClass.Id, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(started, StatusCodes.Status409Conflict, "class-started");
        await TestHttp.AssertProblemAsync(cancelled, StatusCodes.Status409Conflict, "class-cancelled");
    }

    [TestMethod]
    public async Task Join_IdempotentSameKeyAndBody_ReturnsSameResponseAndCreatesOnce()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(user);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        using var first = await TestHttp.PostWaitlistAsync(
            firstClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        using var second = await TestHttp.PostWaitlistAsync(
            secondClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);
        Assert.AreEqual(
            (await TestHttp.ReadJsonAsync(first)).GetRawText(),
            (await TestHttp.ReadJsonAsync(second)).GetRawText());
        Assert.AreEqual(1, (await TestData.GetWaitlistEntriesAsync(user.Id, scheduledClass.Id)).Count);
    }

    [TestMethod]
    public async Task Join_IdempotentSameKeyDifferentBody_Returns409Conflict()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        using var first = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);

        using var second = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            key);

        await TestHttp.AssertProblemAsync(second, StatusCodes.Status409Conflict, "idempotency-key-conflict");
        Assert.AreEqual(1, (await TestData.GetWaitlistEntriesAsync(user.Id, scheduledClass.Id)).Count);
    }

    [TestMethod]
    public async Task Join_SameKeyForDifferentUsers_CreatesIndependentEntries()
    {
        var firstUser = await TestData.CreateUserAsync();
        var secondUser = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(firstUser);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(secondUser);
        var key = NewKey();

        using var first = await TestHttp.PostWaitlistAsync(
            firstClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        using var second = await TestHttp.PostWaitlistAsync(
            secondClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);
        Assert.AreNotEqual(
            (await TestHttp.ReadJsonAsync(first)).GetProperty("id").GetInt64(),
            (await TestHttp.ReadJsonAsync(second)).GetProperty("id").GetInt64());
        Assert.AreEqual(2, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    [TestMethod]
    public async Task Join_ConcurrentSameKey_CreatesSingleEntry()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(user);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        var tasks = new[]
        {
            TestHttp.PostWaitlistAsync(firstClient, new { classId = scheduledClass.Id, seats = 1 }, key),
            TestHttp.PostWaitlistAsync(secondClient, new { classId = scheduledClass.Id, seats = 1 }, key)
        };

        var responses = await Task.WhenAll(tasks);

        try
        {
            Assert.AreEqual(HttpStatusCode.Created, responses[0].StatusCode);
            Assert.AreEqual(HttpStatusCode.Created, responses[1].StatusCode);
            Assert.AreEqual(
                (await TestHttp.ReadJsonAsync(responses[0])).GetProperty("id").GetInt64(),
                (await TestHttp.ReadJsonAsync(responses[1])).GetProperty("id").GetInt64());
            Assert.AreEqual(1, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [TestMethod]
    public async Task Join_WithoutToken_Returns401()
    {
        var user = await TestData.CreateUserAsync();
        var holder = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        await TestData.CreateEnrollmentAsync(holder.Id, scheduledClass.Id, seats: 1);
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.PostWaitlistAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(0, await TestData.CountWaitingEntriesAsync(scheduledClass.Id));
    }

    private static string NewKey()
    {
        return Guid.NewGuid().ToString("N");
    }
}
