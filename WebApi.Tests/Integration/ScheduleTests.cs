using System.Globalization;
using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class ScheduleTests
{
    [TestMethod]
    public async Task GetSchedule_ReturnsPeriodItemsOrderedWithContractAndAggregates()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 10);
        var otherUser = await TestData.CreateUserAsync(remainingVisits: 10);
        var roomId = await TestData.CreateRoomAsync("Schedule main room");
        var baseTime = DateTime.UtcNow.Date.AddDays(40);

        var atFrom = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(7),
            capacity: 5,
            title: "At from");
        var mid1 = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(8),
            capacity: 8,
            title: "Mid one");
        await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(8).AddMinutes(30),
            capacity: 8,
            isCancelled: true,
            title: "Cancelled mid");
        var mid2 = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(9),
            capacity: 10,
            title: "Mid two");
        await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(11),
            capacity: 8,
            title: "At to");
        await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(6),
            capacity: 8,
            title: "Before");

        await TestData.CreateEnrollmentAsync(otherUser.Id, mid2.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(user.Id, mid2.Id, seats: 1);
        await TestData.CreateEnrollmentAsync(user.Id, mid2.Id, seats: 2);
        await TestData.CreateEnrollmentAsync(
            user.Id,
            mid2.Id,
            seats: 4,
            status: EnrollmentStatuses.Cancelled);

        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetScheduleAsync(
            client,
            from: FormatUtc(baseTime.AddHours(7)),
            to: FormatUtc(baseTime.AddHours(11)),
            roomId: roomId.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var json = await TestHttp.ReadJsonAsync(response);
        AssertScheduleShape(json);

        var items = json.GetProperty("items").EnumerateArray().ToList();
        Assert.AreEqual(3, items.Count);
        Assert.AreEqual(atFrom.Id, items[0].GetProperty("classId").GetInt64());
        Assert.AreEqual(mid1.Id, items[1].GetProperty("classId").GetInt64());
        Assert.AreEqual(mid2.Id, items[2].GetProperty("classId").GetInt64());
        Assert.AreEqual(JsonValueKind.Null, json.GetProperty("continuationToken").ValueKind);

        var mid2Json = items[2];
        Assert.AreEqual("Mid two", mid2Json.GetProperty("title").GetString());
        Assert.AreEqual(10, mid2Json.GetProperty("capacity").GetInt32());
        Assert.AreEqual(5, mid2Json.GetProperty("freeSeats").GetInt32());
        Assert.AreEqual(3, mid2Json.GetProperty("mySeats").GetInt32());
        Assert.AreEqual(roomId, mid2Json.GetProperty("room").GetProperty("id").GetInt64());
        Assert.AreEqual("Schedule main room", mid2Json.GetProperty("room").GetProperty("name").GetString());
        Assert.AreEqual(
            baseTime.AddHours(9),
            DateTimeOffset.Parse(mid2Json.GetProperty("startsAt").GetString()!, CultureInfo.InvariantCulture).UtcDateTime);

        Assert.AreEqual(5, items[0].GetProperty("freeSeats").GetInt32());
        Assert.AreEqual(0, items[0].GetProperty("mySeats").GetInt32());
    }

    [TestMethod]
    public async Task GetSchedule_PaginatesWithContinuationToken()
    {
        var user = await TestData.CreateUserAsync();
        var roomId = await TestData.CreateRoomAsync("Schedule paging room");
        var baseTime = DateTime.UtcNow.Date.AddDays(41);

        var created = new List<TestClass>();
        created.Add(await TestData.CreateClassAsync(roomId: roomId, startsAt: baseTime.AddHours(1)));
        created.Add(await TestData.CreateClassAsync(roomId: roomId, startsAt: baseTime.AddHours(2)));
        created.Add(await TestData.CreateClassAsync(roomId: roomId, startsAt: baseTime.AddHours(2)));
        created.Add(await TestData.CreateClassAsync(roomId: roomId, startsAt: baseTime.AddHours(3)));
        created.Add(await TestData.CreateClassAsync(roomId: roomId, startsAt: baseTime.AddHours(4)));

        var expectedIds = created
            .OrderBy(x => x.StartsAt)
            .ThenBy(x => x.Id)
            .Select(x => x.Id)
            .ToList();

        var client = await TestApp.CreateAuthorizedClientAsync(user);
        var actualIds = new List<long>();
        string? token = null;
        var pageSizes = new List<int>();

        for (var page = 0; page < 10; page++)
        {
            using var response = await TestHttp.GetScheduleAsync(
                client,
                from: FormatUtc(baseTime),
                to: FormatUtc(baseTime.AddHours(5)),
                roomId: roomId.ToString(CultureInfo.InvariantCulture),
                limit: "2",
                continuationToken: token);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

            var json = await TestHttp.ReadJsonAsync(response);
            AssertScheduleShape(json);

            var items = json.GetProperty("items").EnumerateArray().ToList();
            pageSizes.Add(items.Count);
            actualIds.AddRange(items.Select(x => x.GetProperty("classId").GetInt64()));

            var tokenElement = json.GetProperty("continuationToken");
            token = tokenElement.ValueKind == JsonValueKind.Null ? null : tokenElement.GetString();

            if (token is null)
            {
                break;
            }
        }

        Assert.IsNull(token);
        CollectionAssert.AreEqual(new[] { 2, 2, 1 }, pageSizes);
        CollectionAssert.AreEqual(expectedIds, actualIds);
    }

    [TestMethod]
    public async Task GetSchedule_FiltersByRoomAndUnknownRoomReturnsEmptyList()
    {
        var user = await TestData.CreateUserAsync();
        var firstRoom = await TestData.CreateRoomAsync("Schedule room A");
        var secondRoom = await TestData.CreateRoomAsync("Schedule room B");
        var baseTime = DateTime.UtcNow.Date.AddDays(42);

        var firstClass = await TestData.CreateClassAsync(roomId: firstRoom, startsAt: baseTime.AddHours(2));
        await TestData.CreateClassAsync(roomId: secondRoom, startsAt: baseTime.AddHours(3));

        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var firstResponse = await TestHttp.GetScheduleAsync(
            client,
            from: FormatUtc(baseTime),
            to: FormatUtc(baseTime.AddHours(5)),
            roomId: firstRoom.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(HttpStatusCode.OK, firstResponse.StatusCode);
        var firstJson = await TestHttp.ReadJsonAsync(firstResponse);
        var firstItems = firstJson.GetProperty("items").EnumerateArray().ToList();
        Assert.AreEqual(1, firstItems.Count);
        Assert.AreEqual(firstClass.Id, firstItems[0].GetProperty("classId").GetInt64());

        using var unknownResponse = await TestHttp.GetScheduleAsync(
            client,
            from: FormatUtc(baseTime),
            to: FormatUtc(baseTime.AddHours(5)),
            roomId: "9999999999");

        Assert.AreEqual(HttpStatusCode.OK, unknownResponse.StatusCode);
        var unknownJson = await TestHttp.ReadJsonAsync(unknownResponse);
        Assert.AreEqual(0, unknownJson.GetProperty("items").GetArrayLength());
        Assert.AreEqual(JsonValueKind.Null, unknownJson.GetProperty("continuationToken").ValueKind);
    }

    [TestMethod]
    public async Task GetSchedule_FreeSeatsIsClampedToZero()
    {
        var user = await TestData.CreateUserAsync();
        var roomId = await TestData.CreateRoomAsync("Schedule clamp room");
        var baseTime = DateTime.UtcNow.Date.AddDays(43);
        var scheduledClass = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(2),
            capacity: 1);
        await TestData.CreateEnrollmentAsync(user.Id, scheduledClass.Id, seats: 3);

        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetScheduleAsync(
            client,
            from: FormatUtc(baseTime),
            to: FormatUtc(baseTime.AddHours(5)),
            roomId: roomId.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var json = await TestHttp.ReadJsonAsync(response);
        var item = json.GetProperty("items")[0];
        Assert.AreEqual(0, item.GetProperty("freeSeats").GetInt32());
        Assert.AreEqual(3, item.GetProperty("mySeats").GetInt32());
    }

    [TestMethod]
    public async Task GetSchedule_ParsesDateTimeWithAndWithoutOffsetAsUtc()
    {
        var user = await TestData.CreateUserAsync();
        var roomId = await TestData.CreateRoomAsync("Schedule time room");
        var baseTime = DateTime.UtcNow.Date.AddDays(44);
        var scheduledClass = await TestData.CreateClassAsync(
            roomId: roomId,
            startsAt: baseTime.AddHours(8));

        var fromWithoutOffset = baseTime.AddHours(7)
            .ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var toWithOffset = baseTime.AddHours(9).AddHours(3)
            .ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "+03:00";

        var client = await TestApp.CreateAuthorizedClientAsync(user);

        using var response = await TestHttp.GetScheduleAsync(
            client,
            from: fromWithoutOffset,
            to: toWithOffset,
            roomId: roomId.ToString(CultureInfo.InvariantCulture));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var json = await TestHttp.ReadJsonAsync(response);
        var items = json.GetProperty("items").EnumerateArray().ToList();
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(scheduledClass.Id, items[0].GetProperty("classId").GetInt64());
    }

    [TestMethod]
    public async Task GetSchedule_WithInvalidQuery_Returns400()
    {
        var user = await TestData.CreateUserAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        var queries = new[]
        {
            (from: (string?)null, to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)null, roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)null, to: (string?)null, roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"abc", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-01", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-02T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-03T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)"abc", limit: (string?)null, token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)"0", token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)"101", token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)"abc", token: (string?)null),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)"not-a-token"),
            (from: (string?)"2030-01-01T00:00:00Z", to: (string?)"2030-01-02T00:00:00Z", roomId: (string?)null, limit: (string?)null, token: (string?)"")
        };

        foreach (var query in queries)
        {
            using var response = await TestHttp.GetScheduleAsync(
                client,
                from: query.from,
                to: query.to,
                roomId: query.roomId,
                limit: query.limit,
                continuationToken: query.token);

            await TestHttp.AssertProblemAsync(response, StatusCodes.Status400BadRequest);
        }
    }

    [TestMethod]
    public async Task GetSchedule_WithoutToken_Returns401()
    {
        var client = await TestApp.CreateClientAsync();

        using var response = await TestHttp.GetScheduleAsync(
            client,
            from: "2030-01-01T00:00:00Z",
            to: "2030-01-02T00:00:00Z");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string FormatUtc(DateTime value)
    {
        return value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }

    private static void AssertScheduleShape(JsonElement json)
    {
        TestHttp.AssertExactProperties(json, "items", "continuationToken");

        foreach (var item in json.GetProperty("items").EnumerateArray())
        {
            TestHttp.AssertExactProperties(
                item,
                "classId",
                "title",
                "startsAt",
                "durationMinutes",
                "room",
                "capacity",
                "freeSeats",
                "mySeats");
            TestHttp.AssertExactProperties(item.GetProperty("room"), "id", "name");
        }
    }
}
