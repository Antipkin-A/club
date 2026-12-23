using System.Net;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class EnrollmentsCancelTests
{
    [TestMethod]
    public async Task Cancel_MoreThanTwoHoursBeforeStart_RefundsAllVisits()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 2,
            startsAt: DateTime.UtcNow.AddMinutes(121));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "status", "refundedVisits");
        Assert.AreEqual(scenario.Enrollment.Id, json.GetProperty("id").GetInt64());
        Assert.AreEqual(EnrollmentStatuses.Cancelled, json.GetProperty("status").GetString());
        Assert.AreEqual(2, json.GetProperty("refundedVisits").GetInt32());

        var stored = await TestData.FindEnrollmentAsync(scenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(EnrollmentStatuses.Cancelled, stored!.Status);
        Assert.AreEqual(2, stored.RefundedSeats);
        Assert.IsNotNull(stored.CancelledAt);
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
        Assert.AreEqual(0, await TestData.CountActiveSeatsAsync(scenario.ScheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_LessThanTwoHoursBeforeStart_DoesNotRefundVisitsButFreesSeats()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 5,
            startsAt: DateTime.UtcNow.AddMinutes(119));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        TestHttp.AssertExactProperties(json, "id", "status", "refundedVisits");
        Assert.AreEqual(0, json.GetProperty("refundedVisits").GetInt32());

        var stored = await TestData.FindEnrollmentAsync(scenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(EnrollmentStatuses.Cancelled, stored!.Status);
        Assert.AreEqual(0, stored.RefundedSeats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
        Assert.AreEqual(0, await TestData.CountActiveSeatsAsync(scenario.ScheduledClass.Id));
    }

    [TestMethod]
    public async Task Cancel_WhenClassCancelledBeforeStart_RefundsAllVisits()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 3,
            remainingVisits: 1,
            startsAt: DateTime.UtcNow.AddMinutes(30),
            classCancelled: true);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        Assert.AreEqual(3, json.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task Cancel_WhenClassCancelledAndStarted_IsAllowedAndRefundsAllVisits()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 2,
            startsAt: DateTime.UtcNow.AddHours(-2),
            classCancelled: true);
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        Assert.AreEqual(2, json.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task Cancel_WhenClassStarted_Returns409ClassStarted()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 5,
            startsAt: DateTime.UtcNow.AddMinutes(-1));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status409Conflict, "class-started");

        var stored = await TestData.FindEnrollmentAsync(scenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(EnrollmentStatuses.Active, stored!.Status);
        Assert.AreEqual(0, stored.RefundedSeats);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task Cancel_RepeatedCallReturnsSameResultAndDoesNotRefundTwice()
    {
        var scenario = await CreateScenarioAsync(
            enrollmentSeats: 2,
            remainingVisits: 2,
            startsAt: DateTime.UtcNow.AddHours(3));
        var client = await TestApp.CreateAuthorizedClientAsync(scenario.User);

        using var first = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());
        using var second = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var firstJson = await TestHttp.ReadJsonAsync(first);
        var secondJson = await TestHttp.ReadJsonAsync(second);

        Assert.AreEqual(firstJson.GetRawText(), secondJson.GetRawText());
        Assert.AreEqual(2, secondJson.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(4, await TestData.GetPassRemainingVisitsAsync(scenario.User.PassId));
    }

    [TestMethod]
    public async Task Cancel_WhenEnrollmentAlreadyCancelledOnStartedClass_ReturnsStoredRefund()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync(
            startsAt: DateTime.UtcNow.AddHours(-1),
            isCancelled: false,
            capacity: 10);
        var enrollment = await TestData.CreateEnrollmentAsync(
            user.Id,
            scheduledClass.Id,
            seats: 3,
            status: EnrollmentStatuses.Cancelled,
            refundedSeats: 3);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostCancelAsync(client, enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        Assert.AreEqual(3, json.GetProperty("refundedVisits").GetInt32());
        Assert.AreEqual(EnrollmentStatuses.Cancelled, json.GetProperty("status").GetString());
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(user.PassId));
    }

    [TestMethod]
    public async Task Cancel_WhenMissingOrForeign_Returns404()
    {
        var victimScenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var attacker = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(attacker);

        using var missing = await TestHttp.PostCancelAsync(client, "9999999999");
        using var foreign = await TestHttp.PostCancelAsync(client, victimScenario.Enrollment.Id.ToString());

        await TestHttp.AssertProblemAsync(missing, StatusCodes.Status404NotFound);
        await TestHttp.AssertProblemAsync(foreign, StatusCodes.Status404NotFound);

        var stored = await TestData.FindEnrollmentAsync(victimScenario.Enrollment.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual(EnrollmentStatuses.Active, stored!.Status);
        Assert.AreEqual(5, await TestData.GetPassRemainingVisitsAsync(victimScenario.User.PassId));
    }

    [TestMethod]
    public async Task Cancel_WithNonNumericId_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.PostCancelAsync(client, "abc");

        await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
    }

    [TestMethod]
    public async Task Cancel_WithoutToken_Returns401()
    {
        var scenario = await CreateScenarioAsync(enrollmentSeats: 2, remainingVisits: 5);
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.PostCancelAsync(client, scenario.Enrollment.Id.ToString());

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(EnrollmentStatuses.Active, (await TestData.FindEnrollmentAsync(scenario.Enrollment.Id))!.Status);
    }

    private static async Task<CancelScenario> CreateScenarioAsync(
        int enrollmentSeats = 2,
        int remainingVisits = 5,
        DateTime? startsAt = null,
        bool classCancelled = false,
        int capacity = 10)
    {
        var user = await TestData.CreateUserAsync(remainingVisits: remainingVisits);
        var scheduledClass = await TestData.CreateClassAsync(
            startsAt: startsAt,
            capacity: capacity,
            isCancelled: classCancelled);
        var enrollment = await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: enrollmentSeats);

        return new CancelScenario(user, scheduledClass, enrollment);
    }

    private sealed record CancelScenario(
        TestUser User,
        TestClass ScheduledClass,
        Enrollment Enrollment);
}
