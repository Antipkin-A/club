using System.Globalization;
using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class AnalyticsTests
{
    [TestMethod]
    public async Task GetLoad_AsAdmin_ReturnsAggregatesOrderedWithExactContract()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var user = await TestData.CreateUserAsync();
        var roomOne = await TestData.CreateRoomAsync("Analytics API room one");
        var roomTwo = await TestData.CreateRoomAsync("Analytics API room two");
        var dayOne = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(70);
        var dayTwo = dayOne.AddDays(1);
        var dayThree = dayOne.AddDays(2);
        var startsAt = dayOne.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);

        var classOne = await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: startsAt,
            capacity: 5);
        await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: startsAt.AddHours(1),
            capacity: 4);
        await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: startsAt.AddHours(2),
            capacity: 9,
            isCancelled: true);
        await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: dayTwo.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
            capacity: 3);
        var classFour = await TestData.CreateClassAsync(
            roomId: roomTwo,
            startsAt: startsAt.AddHours(3),
            capacity: 6);
        await TestData.CreateClassAsync(
            roomId: roomOne,
            startsAt: dayThree.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
            capacity: 4);

        await TestData.CreateEnrollmentAsync(user.Id, classOne.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(
            user.Id,
            classOne.Id,
            seats: 5,
            status: EnrollmentStatuses.Cancelled);
        await TestData.CreateEnrollmentAsync(user.Id, classFour.Id, seats: 1);

        var client = await TestApp.CreateAuthorizedClientAsync(admin);

        using var response = await TestHttp.GetAnalyticsLoadAsync(
            client,
            from: FormatDate(dayOne),
            to: FormatDate(dayTwo));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertAnalyticsShape(json);

        var items = json.GetProperty("items").EnumerateArray().ToList();
        Assert.AreEqual(3, items.Count);

        AssertItem(items[0], dayOne, roomOne, "Analytics API room one", 2, 9, 2);
        AssertItem(items[1], dayOne, roomTwo, "Analytics API room two", 1, 6, 1);
        AssertItem(items[2], dayTwo, roomOne, "Analytics API room one", 1, 3, 0);
    }

    [TestMethod]
    public async Task GetLoad_ToEqualsFromAndRoomFilterWorks()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var roomOne = await TestData.CreateRoomAsync("Analytics filter room one");
        var roomTwo = await TestData.CreateRoomAsync("Analytics filter room two");
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(71);
        var startsAt = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);

        await TestData.CreateClassAsync(roomId: roomOne, startsAt: startsAt, capacity: 4);
        await TestData.CreateClassAsync(roomId: roomTwo, startsAt: startsAt, capacity: 7);

        var client = await TestApp.CreateAuthorizedClientAsync(admin);

        using var response = await TestHttp.GetAnalyticsLoadAsync(
            client,
            from: FormatDate(day),
            to: FormatDate(day),
            roomId: roomOne.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var json = await TestHttp.ReadJsonAsync(response);
        var items = json.GetProperty("items").EnumerateArray().ToList();
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(roomOne, items[0].GetProperty("room").GetProperty("id").GetInt64());
        Assert.AreEqual(4, items[0].GetProperty("totalCapacity").GetInt32());

        using var missing = await TestHttp.GetAnalyticsLoadAsync(
            client,
            from: FormatDate(day),
            to: FormatDate(day),
            roomId: "9999999999");

        Assert.AreEqual(HttpStatusCode.OK, missing.StatusCode);
        var missingJson = await TestHttp.ReadJsonAsync(missing);
        Assert.AreEqual(0, missingJson.GetProperty("items").GetArrayLength());
    }

    [TestMethod]
    public async Task GetLoad_WhenNonAdmin_Returns403()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetAnalyticsLoadAsync(
            client,
            from: "2030-01-01",
            to: "2030-01-02");

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task GetLoad_WithoutToken_Returns401()
    {
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.GetAnalyticsLoadAsync(
            client,
            from: "2030-01-01",
            to: "2030-01-02");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task GetLoad_WithInvalidQuery_Returns400()
    {
        var admin = await TestData.CreateUserAsync(role: "admin");
        var client = await TestApp.CreateAuthorizedClientAsync(admin);

        var queries = new[]
        {
            (from: (string?)null, to: (string?)"2030-01-02", roomId: (string?)null),
            (from: (string?)"2030-01-01", to: (string?)null, roomId: (string?)null),
            (from: (string?)null, to: (string?)null, roomId: (string?)null),
            (from: (string?)"abc", to: (string?)"2030-01-02", roomId: (string?)null),
            (from: (string?)"2030-01-01", to: (string?)"abc", roomId: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02", roomId: (string?)null),
            (from: (string?)"2030-01-01", to: (string?)"2030-01-02T00:00:00", roomId: (string?)null),
            (from: (string?)"2030-1-1", to: (string?)"2030-01-02", roomId: (string?)null),
            (from: (string?)"2030-01-02", to: (string?)"2030-01-01", roomId: (string?)null),
            (from: (string?)"2030-01-01", to: (string?)"2030-01-02", roomId: (string?)"abc"),
            (from: (string?)"2030-01-01", to: (string?)"2030-01-02", roomId: (string?)"")
        };

        foreach (var query in queries)
        {
            using var response = await TestHttp.GetAnalyticsLoadAsync(
                client,
                from: query.from,
                to: query.to,
                roomId: query.roomId);

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }
    }

    private static string FormatDate(DateOnly value)
    {
        return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static void AssertItem(
        JsonElement item,
        DateOnly date,
        long roomId,
        string roomName,
        int classesCount,
        int totalCapacity,
        int bookedSeats)
    {
        Assert.AreEqual(FormatDate(date), item.GetProperty("date").GetString());
        Assert.AreEqual(roomId, item.GetProperty("room").GetProperty("id").GetInt64());
        Assert.AreEqual(roomName, item.GetProperty("room").GetProperty("name").GetString());
        Assert.AreEqual(classesCount, item.GetProperty("classesCount").GetInt32());
        Assert.AreEqual(totalCapacity, item.GetProperty("totalCapacity").GetInt32());
        Assert.AreEqual(bookedSeats, item.GetProperty("bookedSeats").GetInt32());
    }

    private static void AssertAnalyticsShape(JsonElement json)
    {
        TestHttp.AssertExactProperties(json, "items");

        foreach (var item in json.GetProperty("items").EnumerateArray())
        {
            TestHttp.AssertExactProperties(
                item,
                "date",
                "room",
                "classesCount",
                "totalCapacity",
                "bookedSeats");
            TestHttp.AssertExactProperties(item.GetProperty("room"), "id", "name");
        }
    }
}
