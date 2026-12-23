using System.Globalization;
using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class EnrollmentsCreateTests
{
    [TestMethod]
    public async Task Create_WhenValid_Returns201WithExactContractAndPersistsState()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "classId", "seats", "status", "createdAt");

        var enrollmentId = json.GetProperty("id").GetInt64();
        Assert.IsTrue(enrollmentId > 0);
        Assert.AreEqual(scheduledClass.Id, json.GetProperty("classId").GetInt64());
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(EnrollmentStatuses.Active, json.GetProperty("status").GetString());

        var createdAtText = json.GetProperty("createdAt").GetString();
        Assert.IsNotNull(createdAtText);
        Assert.IsTrue(createdAtText.EndsWith("Z", StringComparison.Ordinal));
        var createdAt = DateTimeOffset.Parse(createdAtText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).UtcDateTime;

        var stored = await TestData.FindEnrollmentAsync(enrollmentId);
        Assert.IsNotNull(stored);
        Assert.AreEqual(user.Id, stored!.UserId);
        Assert.AreEqual(scheduledClass.Id, stored.ClassId);
        Assert.AreEqual(2, stored.Seats);
        Assert.AreEqual(EnrollmentStatuses.Active, stored.Status);
        Assert.AreEqual(stored.CreatedAt, createdAt);
        Assert.AreEqual(3, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_IgnoresUnknownBodyFields()
    {
        var user = await TestData.CreateUserAsync();
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        var body = JsonSerializer.Serialize(new
        {
            classId = scheduledClass.Id,
            seats = 1,
            unknown = "ignored",
            nested = new { a = 1 }
        });

        using var response = await TestHttp.PostEnrollmentRawAsync(
            client,
            TestHttp.RawJsonContent(body),
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "classId", "seats", "status", "createdAt");
    }

    [TestMethod]
    public async Task Create_WithMissingOrBlankIdempotencyKey_Returns400()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        foreach (var key in new string?[] { null, string.Empty, "   ", "\t" })
        {
            using var response = await TestHttp.PostEnrollmentAsync(
                client,
                new { classId = scheduledClass.Id, seats = 1 },
                key);

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }

        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WithInvalidBody_Returns400()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        var bodies = new[]
        {
            string.Empty,
            "{",
            "null",
            "{}",
            JsonSerializer.Serialize(new { classId = scheduledClass.Id }),
            JsonSerializer.Serialize(new { classId = scheduledClass.Id, seats = 0 }),
            JsonSerializer.Serialize(new { classId = scheduledClass.Id, seats = -1 }),
            JsonSerializer.Serialize(new { classId = scheduledClass.Id, seats = "abc" }),
            JsonSerializer.Serialize(new { classId = "abc", seats = 1 }),
            JsonSerializer.Serialize(new { classId = 1.5, seats = 1 })
        };

        foreach (var body in bodies)
        {
            using var response = await TestHttp.PostEnrollmentRawAsync(
                client,
                TestHttp.RawJsonContent(body),
                NewKey());

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }

        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenClassNotFound_Returns404AndLeavesNoTrace()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = 9_999_999_999L, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status404NotFound);
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenClassCancelled_Returns409ClassCancelled()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(isCancelled: true);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "class-cancelled");
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenClassStarted_Returns409ClassStarted()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(startsAt: DateTime.UtcNow.AddMinutes(-1));
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "class-started");
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenPassExpired_Returns409PassExpired()
    {
        var user = await TestData.CreateUserAsync(
            remainingVisits: 5,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "pass-expired");
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenPassValidUntilToday_Returns201()
    {
        var user = await TestData.CreateUserAsync(
            remainingVisits: 3,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow));
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.AreEqual(2, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenPassExhausted_Returns409PassExhausted()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 1);
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "pass-exhausted");
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(1, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WhenCapacityExceeded_Returns409CapacityExceeded()
    {
        var otherUser = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 3);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 2);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "capacity-exceeded");
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_CapacityIgnoresCancelledEnrollments()
    {
        var otherUser = await TestData.CreateUserAsync();
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 2);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scheduledClass.Id, seats: 2, status: EnrollmentStatuses.Cancelled);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
    }

    [TestMethod]
    public async Task Create_MultipleEnrollmentsForSameUserAndClass_AreAllowed()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var first = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());
        using var second = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);

        var firstJson = await TestHttp.ReadJsonAsync(first);
        var secondJson = await TestHttp.ReadJsonAsync(second);

        Assert.AreNotEqual(firstJson.GetProperty("id").GetInt64(), secondJson.GetProperty("id").GetInt64());
        Assert.AreEqual(2, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(2, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_IdempotentSameKeyAndBody_ReturnsSame201BodyAndCreatesOnce()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(user);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        using var first = await TestHttp.PostEnrollmentAsync(
            firstClient,
            new { classId = scheduledClass.Id, seats = 2 },
            key);
        using var second = await TestHttp.PostEnrollmentAsync(
            secondClient,
            new { classId = scheduledClass.Id, seats = 2 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);

        var firstJson = await TestHttp.ReadJsonAsync(first);
        var secondJson = await TestHttp.ReadJsonAsync(second);

        Assert.AreEqual(firstJson.GetRawText(), secondJson.GetRawText());
        Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(3, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_IdempotentSameKeyWithDifferentBody_Returns409Conflict()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        using var first = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);

        using var second = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 2 },
            key);

        await TestHttp.AssertProblemAsync(second, StatusCodes.Status409Conflict, "idempotency-key-conflict");
        Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_SameKeyForDifferentUsers_CreatesIndependentEnrollments()
    {
        var firstUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var secondUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(firstUser);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(secondUser);
        var key = NewKey();

        using var first = await TestHttp.PostEnrollmentAsync(
            firstClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        using var second = await TestHttp.PostEnrollmentAsync(
            secondClient,
            new { classId = scheduledClass.Id, seats = 1 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);

        var firstJson = await TestHttp.ReadJsonAsync(first);
        var secondJson = await TestHttp.ReadJsonAsync(second);

        Assert.AreNotEqual(firstJson.GetProperty("id").GetInt64(), secondJson.GetProperty("id").GetInt64());
        Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(firstUser.Id));
        Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(secondUser.Id));
    }

    [TestMethod]
    public async Task Create_ConcurrentRequestsWithSameKey_CreateSingleEnrollment()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(user);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(user);
        var key = NewKey();

        var tasks = new[]
        {
            TestHttp.PostEnrollmentAsync(firstClient, new { classId = scheduledClass.Id, seats = 2 }, key),
            TestHttp.PostEnrollmentAsync(secondClient, new { classId = scheduledClass.Id, seats = 2 }, key)
        };

        var responses = await Task.WhenAll(tasks);

        try
        {
            Assert.AreEqual(HttpStatusCode.Created, responses[0].StatusCode);
            Assert.AreEqual(HttpStatusCode.Created, responses[1].StatusCode);

            var firstJson = await TestHttp.ReadJsonAsync(responses[0]);
            var secondJson = await TestHttp.ReadJsonAsync(responses[1]);

            Assert.AreEqual(firstJson.GetProperty("id").GetInt64(), secondJson.GetProperty("id").GetInt64());
            Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(user.Id));
            Assert.AreEqual(3, await TestData.GetPassRemainingVisitsAsync(user.PassId));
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
    public async Task Create_ConcurrentRequestsWithDifferentKeys_DoNotOverbookCapacity()
    {
        var firstUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var secondUser = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 1);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(firstUser);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(secondUser);

        var tasks = new[]
        {
            TestHttp.PostEnrollmentAsync(firstClient, new { classId = scheduledClass.Id, seats = 1 }, NewKey()),
            TestHttp.PostEnrollmentAsync(secondClient, new { classId = scheduledClass.Id, seats = 1 }, NewKey())
        };

        var responses = await Task.WhenAll(tasks);

        try
        {
            var statuses = responses.Select(x => x.StatusCode).OrderBy(x => x).ToArray();

            CollectionAssert.AreEqual(
                new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
                statuses);

            var conflict = responses.Single(x => x.StatusCode == HttpStatusCode.Conflict);
            await TestHttp.AssertProblemAsync(conflict, StatusCodes.Status409Conflict, "capacity-exceeded");

            var firstRemaining = await TestData.GetPassRemainingVisitsAsync(firstUser.PassId);
            var secondRemaining = await TestData.GetPassRemainingVisitsAsync(secondUser.PassId);

            Assert.AreEqual(9, firstRemaining + secondRemaining);
            Assert.AreEqual(1, await TestData.CountActiveSeatsAsync(scheduledClass.Id));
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
    public async Task Create_ConcurrentRequestsForSameUser_DoNotOverdrawPass()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 2);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var firstClient = await TestApp.CreateAuthorizedClientAsync(user);
        var secondClient = await TestApp.CreateAuthorizedClientAsync(user);

        var tasks = new[]
        {
            TestHttp.PostEnrollmentAsync(firstClient, new { classId = scheduledClass.Id, seats = 2 }, NewKey()),
            TestHttp.PostEnrollmentAsync(secondClient, new { classId = scheduledClass.Id, seats = 2 }, NewKey())
        };

        var responses = await Task.WhenAll(tasks);

        try
        {
            var statuses = responses.Select(x => x.StatusCode).OrderBy(x => x).ToArray();

            CollectionAssert.AreEqual(
                new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
                statuses);

            var conflict = responses.Single(x => x.StatusCode == HttpStatusCode.Conflict);
            await TestHttp.AssertProblemAsync(conflict, StatusCodes.Status409Conflict, "pass-exhausted");
            Assert.AreEqual(0, await TestData.GetPassRemainingVisitsAsync(user.PassId));
            Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(user.Id));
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
    public async Task Create_WithoutToken_Returns401()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            NewKey());

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(0, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Create_WithLongIdempotencyKey_IsIdempotent()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var key = new string('k', 5000);

        using var first = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            key);
        using var second = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            key);

        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, second.StatusCode);

        var firstJson = await TestHttp.ReadJsonAsync(first);
        var secondJson = await TestHttp.ReadJsonAsync(second);

        Assert.AreEqual(firstJson.GetProperty("id").GetInt64(), secondJson.GetProperty("id").GetInt64());
        Assert.AreEqual(1, await TestData.CountUserEnrollmentsAsync(user.Id));
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    private static string NewKey()
    {
        return Guid.NewGuid().ToString("N");
    }
}
