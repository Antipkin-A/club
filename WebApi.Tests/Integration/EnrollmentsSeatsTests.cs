using System.Globalization;
using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class EnrollmentsSeatsTests
{
    [TestMethod]
    public async Task ChangeSeats_Increase_Returns200WithFullCardAndUpdatesState()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5, capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 4 });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);

        Assert.AreEqual(scenario.Enrollment.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual(EnrollmentStatuses.Active, json.GetProperty("status").GetString());
        Assert.AreEqual(4, json.GetProperty("seats").GetInt32());
        Assert.IsTrue(json.GetProperty("createdAt").GetString()!.EndsWith("Z", StringComparison.Ordinal));

        var classJson = json.GetProperty("class");
        Assert.AreEqual(scenario.ScheduledClass.Id, classJson.GetProperty("id").GetInt64());
        Assert.AreEqual(scenario.ScheduledClass.Title, classJson.GetProperty("title").GetString());
        Assert.AreEqual(scenario.ScheduledClass.DurationMinutes, classJson.GetProperty("durationMinutes").GetInt32());
        Assert.IsFalse(classJson.GetProperty("isCancelled").GetBoolean());

        var roomJson = classJson.GetProperty("room");
        Assert.AreEqual(scenario.ScheduledClass.RoomId, roomJson.GetProperty("id").GetInt64());
        Assert.IsFalse(string.IsNullOrWhiteSpace(roomJson.GetProperty("name").GetString()));

        var passJson = json.GetProperty("pass");
        Assert.AreEqual(3, passJson.GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(
            scenario.ValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            passJson.GetProperty("validUntil").GetString());

        var stored = await TestData.FindEnrollmentAsync(scenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(4, stored!.Seats);
        Assert.AreEqual(3, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_Decrease_RefundsVisitsEvenWhenPassExpiredAndExhausted()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 3,
            remainingVisits: 0,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 1 });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);
        Assert.AreEqual(1, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(2, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());

        var stored = await TestData.FindEnrollmentAsync(scenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(1, stored!.Seats);
        Assert.AreEqual(2, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_SameValue_PassesStateChecksAndChangesNothing()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 0,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 2 });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(0, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());

        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(0, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_IncreaseWhenPassExpired_Returns409PassExpired()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 5,
            validUntil: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 3 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "pass-expired");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_IncreaseWhenPassExhausted_Returns409PassExhausted()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 1);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 4 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "pass-exhausted");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(1, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_IncreaseWhenCapacityExceeded_Returns409CapacityExceeded()
    {
        var otherUser = await TestData.CreateUserAsync();
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5, capacity: 4);
        await TestData.CreateEnrollmentAsync(otherUser.Id, scenario.ScheduledClass.Id, seats: 2);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 3 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "capacity-exceeded");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_CapacityIgnoresCancelledEnrollments()
    {
        var otherUser = await TestData.CreateUserAsync();
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5, capacity: 3);
        await TestData.CreateEnrollmentAsync(
            otherUser.Id,
            scenario.ScheduledClass.Id,
            seats: 2,
            status: EnrollmentStatuses.Cancelled);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 3 });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(3, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
    }

    [TestMethod]
    public async Task ChangeSeats_WhenEnrollmentCancelled_Returns409EnrollmentCancelled()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var cancelled = await TestData.CreateEnrollmentAsync(
            scenario.User.Id,
            scenario.ScheduledClass.Id,
            seats: 2,
            status: EnrollmentStatuses.Cancelled);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, cancelled.Id.ToString(), new { seats = 1 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "enrollment-cancelled");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(cancelled.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_WhenClassCancelled_Returns409ClassCancelled()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5, classCancelled: true);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 1 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "class-cancelled");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_WhenClassStarted_Returns409ClassStarted()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 5,
            startsAt: DateTime.UtcNow.AddMinutes(-1));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 1 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "class-started");
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_WhenEnrollmentMissingOrForeign_Returns404()
    {
        var victimScenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var attacker = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(attacker);

        using var missing = await TestHttp.PostSeatsAsync(client, "9999999999", new { seats = 1 });
        using var foreign = await TestHttp.PostSeatsAsync(
            client,
            victimScenario.Enrollment.Id.ToString(),
            new { seats = 1 });

        await TestHttp.AssertProblemAsync(missing, StatusCodes.Status404NotFound);
        await TestHttp.AssertProblemAsync(foreign, StatusCodes.Status404NotFound);

        var stored = await TestData.FindEnrollmentAsync(victimScenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(2, stored!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(victimScenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_WithNonNumericId_Returns400()
    {
        var scenario = await CreateScenarioAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsAsync(client, "abc", new { seats = 1 });

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
    }

    [TestMethod]
    public async Task ChangeSeats_WithInvalidBody_Returns400()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);
        var id = scenario.Enrollment.Id.ToString();

        var bodies = new[]
        {
            string.Empty,
            "{",
            "null",
            "{}",
            """{"seats":0}""",
            """{"seats":-1}""",
            """{"seats":"abc"}"""
        };

        foreach (var body in bodies)
        {
            using var response = await TestHttp.PostSeatsRawAsync(client, id, TestHttp.RawJsonContent(body));

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }

        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_IgnoresUnknownBodyFields()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostSeatsRawAsync(
            client,
            scenario.Enrollment.Id.ToString(),
            TestHttp.RawJsonContent("""{"seats":3,"unknown":true}"""));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(3, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task ChangeSeats_WithoutToken_Returns401()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 1 });

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(2, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Seats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    private static async Task<SeatsScenario> CreateScenarioAsync(
        int enrollmentSeats = 2,
        int remainingVisits = 10,
        DateOnly? validUntil = null,
        int capacity = 10,
        bool classCancelled = false,
        DateTime? startsAt = null)
    {
        var resolvedValidUntil = validUntil ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30));
        var user = await TestData.CreateUserAsync(remainingVisits: remainingVisits, validUntil: resolvedValidUntil);
        var scheduledClass = await TestData.CreateClassAsync(
            startsAt: startsAt,
            capacity: capacity,
            isCancelled: classCancelled);

        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: enrollmentSeats);

        return new SeatsScenario(
            user,
            scheduledClass,
            enrollment,
            resolvedValidUntil);
    }

    private static void AssertCardShape(JsonElement json)
    {
        TestHttp.AssertExactProperties(json, "id", "status", "seats", "createdAt", "class", "pass");

        var classJson = json.GetProperty("class");
        TestHttp.AssertExactProperties(classJson, "id", "title", "startsAt", "durationMinutes", "isCancelled", "room");

        var roomJson = classJson.GetProperty("room");
        TestHttp.AssertExactProperties(roomJson, "id", "name");

        var passJson = json.GetProperty("pass");
        TestHttp.AssertExactProperties(passJson, "remainingVisits", "validUntil");
    }

    private sealed record SeatsScenario(
        TestUser User,
        TestClass ScheduledClass,
        Enrollment Enrollment,
        DateOnly ValidUntil);
}
