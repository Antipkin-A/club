using System.Globalization;
using System.Net;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class EnrollmentsCardTests
{
    [TestMethod]
    public async Task GetCard_WhenValid_Returns200WithExactContract()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 7, capacity: 10);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);

        Assert.AreEqual(scenario.Enrollment.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual(EnrollmentStatuses.Active, json.GetProperty("status").GetString());
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.IsTrue(json.GetProperty("createdAt").GetString()!.EndsWith("Z", StringComparison.Ordinal));

        var classJson = json.GetProperty("class");
        Assert.AreEqual(scenario.ScheduledClass.Id, classJson.GetProperty("id").GetInt64());
        Assert.AreEqual(scenario.ScheduledClass.Title, classJson.GetProperty("title").GetString());
        Assert.AreEqual(scenario.ScheduledClass.DurationMinutes, classJson.GetProperty("durationMinutes").GetInt32());
        Assert.IsFalse(classJson.GetProperty("isCancelled").GetBoolean());
        Assert.IsTrue(classJson.GetProperty("startsAt").GetString()!.EndsWith("Z", StringComparison.Ordinal));

        var roomJson = classJson.GetProperty("room");
        Assert.AreEqual(scenario.ScheduledClass.RoomId, roomJson.GetProperty("id").GetInt64());
        Assert.IsFalse(string.IsNullOrWhiteSpace(roomJson.GetProperty("name").GetString()));

        var passJson = json.GetProperty("pass");
        Assert.AreEqual(7, passJson.GetProperty("remainingVisits").GetInt32());
        Assert.AreEqual(
            scenario.ValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            passJson.GetProperty("validUntil").GetString());
    }

    [TestMethod]
    public async Task GetCard_WhenEnrollmentCancelled_Returns200WithCancelledStatus()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 4);
        var scheduledClass = await TestData.CreateClassAsync();
        var enrollment = await TestData.CreateEnrollmentAsync(
            user.Id,
            scheduledClass.Id,
            seats: 2,
            status: EnrollmentStatuses.Cancelled,
            refundedSeats: 2);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetCardAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);
        Assert.AreEqual(EnrollmentStatuses.Cancelled, json.GetProperty("status").GetString());
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
    }

    [TestMethod]
    public async Task GetCard_WhenClassCancelled_Returns200WithCancelledClass()
    {
        var scenario = await CreateScenarioAsync(classCancelled: true);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertCardShape(json);
        Assert.IsTrue(json.GetProperty("class").GetProperty("isCancelled").GetBoolean());
    }

    [TestMethod]
    public async Task GetCard_WhenMissingOrForeign_Returns404()
    {
        var scenario = await CreateScenarioAsync();
        var attacker = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(attacker);

        using var missing = await TestHttp.GetCardAsync(client, "9999999999");
        using var foreign = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());

        await TestHttp.AssertProblemAsync(missing, StatusCodes.Status404NotFound);
        await TestHttp.AssertProblemAsync(foreign, StatusCodes.Status404NotFound);
    }

    [TestMethod]
    public async Task GetCard_WithNonNumericId_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetCardAsync(client, "abc");

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
    }

    [TestMethod]
    public async Task GetCard_WithoutToken_Returns401()
    {
        var scenario = await CreateScenarioAsync();
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task GetCard_AfterSeatsChange_ReturnsActualValues()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using (var first = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
            var firstJson = await TestHttp.ReadJsonAsync(first);
            Assert.AreEqual(2, firstJson.GetProperty("seats").GetInt32());
            Assert.AreEqual(5, firstJson.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        }

        using (var change = await TestHttp.PostSeatsAsync(client, scenario.Enrollment.Id.ToString(), new { seats = 4 }))
        {
            Assert.AreEqual(HttpStatusCode.OK, change.StatusCode);
        }

        using var second = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var json = await TestHttp.ReadJsonAsync(second);
        Assert.AreEqual(4, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(3, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }

    [TestMethod]
    public async Task GetCard_AfterCancel_ReturnsActualValues()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 2,
            startsAt: DateTime.UtcNow.AddHours(3));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using (var first = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
            var firstJson = await TestHttp.ReadJsonAsync(first);
            Assert.AreEqual(EnrollmentStatuses.Active, firstJson.GetProperty("status").GetString());
            Assert.AreEqual(2, firstJson.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        }

        using (var cancel = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        }

        using var second = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var json = await TestHttp.ReadJsonAsync(second);
        Assert.AreEqual(EnrollmentStatuses.Cancelled, json.GetProperty("status").GetString());
        Assert.AreEqual(2, json.GetProperty("seats").GetInt32());
        Assert.AreEqual(4, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }

    [TestMethod]
    public async Task GetCard_AfterAnotherEnrollmentConsumesVisits_ReturnsActualPassState()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 1, remainingVisits: 5);
        var otherClass = await TestData.CreateClassAsync(capacity: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using (var first = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
            var firstJson = await TestHttp.ReadJsonAsync(first);
            Assert.AreEqual(5, firstJson.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        }

        using (var create = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = otherClass.Id, seats = 2 },
            Guid.NewGuid().ToString("N")))
        {
            Assert.AreEqual(HttpStatusCode.Created, create.StatusCode);
        }

        using var second = await TestHttp.GetCardAsync(client, scenario.Enrollment.Id.ToString());
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var json = await TestHttp.ReadJsonAsync(second);
        Assert.AreEqual(3, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }

    [TestMethod]
    public async Task GetCard_OfConvertedWaitlistUser_SeesUpdatedPass()
    {
        var canceller = await TestData.CreateUserAsync(remainingVisits: 1);
        var waitingUser = await TestData.CreateUserAsync(remainingVisits: 3);
        var waitingClass = await TestData.CreateClassAsync(capacity: 1);
        var otherClass = await TestData.CreateClassAsync(capacity: 5);

        var cancelEnrollment = await TestData.CreateEnrollmentAsync(canceller.Id, waitingClass.Id, seats: 1);
        var waitingEnrollment = await TestData.CreateEnrollmentAsync(waitingUser.Id, otherClass.Id, seats: 1);
        await TestData.CreateWaitlistEntryAsync(waitingUser.Id, waitingClass.Id, seats: 1);

        var cancellerClient = await TestApp.CreateAuthorizedClientAsync(canceller);
        var waitingClient = await TestApp.CreateAuthorizedClientAsync(waitingUser);

        using (var first = await TestHttp.GetCardAsync(waitingClient, waitingEnrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
            var firstJson = await TestHttp.ReadJsonAsync(first);
            Assert.AreEqual(3, firstJson.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
        }

        using (var cancel = await TestHttp.PostCancelAsync(cancellerClient, cancelEnrollment.Id.ToString()))
        {
            Assert.AreEqual(HttpStatusCode.OK, cancel.StatusCode);
        }

        using var second = await TestHttp.GetCardAsync(waitingClient, waitingEnrollment.Id.ToString());
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var json = await TestHttp.ReadJsonAsync(second);
        Assert.AreEqual(2, json.GetProperty("pass").GetProperty("remainingVisits").GetInt32());
    }

    private static async Task<CardScenario> CreateScenarioAsync(
        int enrollmentSeats = 2,
        int remainingVisits = 5,
        int capacity = 10,
        bool classCancelled = false,
        DateTime? startsAt = null)
    {
        var validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30));
        var user = await TestData.CreateUserAsync(remainingVisits: remainingVisits, validUntil: validUntil);
        var scheduledClass = await TestData.CreateClassAsync(
            startsAt: startsAt,
            capacity: capacity,
            isCancelled: classCancelled);
        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: enrollmentSeats);

        return new CardScenario(user, scheduledClass, enrollment, validUntil);
    }

    private static void AssertCardShape(System.Text.Json.JsonElement json)
    {
        TestHttp.AssertExactProperties(json, "id", "status", "seats", "createdAt", "class", "pass");

        var classJson = json.GetProperty("class");
        TestHttp.AssertExactProperties(classJson, "id", "title", "startsAt", "durationMinutes", "isCancelled", "room");

        var roomJson = classJson.GetProperty("room");
        TestHttp.AssertExactProperties(roomJson, "id", "name");

        var passJson = json.GetProperty("pass");
        TestHttp.AssertExactProperties(passJson, "remainingVisits", "validUntil");
    }

    private sealed record CardScenario(
        TestUser User,
        TestClass ScheduledClass,
        Enrollment Enrollment,
        DateOnly ValidUntil);
}
