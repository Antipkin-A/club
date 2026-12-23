using System.Net;
using Microsoft.AspNetCore.Http;
using WebApi.Tests.Infrastructure;

namespace WebApi.Tests.Integration;

[TestClass]
public class RateLimitTests
{
    [TestMethod]
    public async Task EnrollmentEndpoints_ShareLimitOf60RequestsPerMinute()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var scheduledClass = await TestData.CreateClassAsync();
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        for (var i = 0; i < 30; i++)
        {
            using var response = await TestHttp.PostEnrollmentAsync(
                client,
                new { classId = scheduledClass.Id, seats = 0 },
                Guid.NewGuid().ToString("N"));

            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        }

        for (var i = 0; i < 30; i++)
        {
            using var response = await TestHttp.PostSeatsAsync(client, "1", new { seats = 0 });

            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await TestHttp.PostEnrollmentAsync(
            client,
            new { classId = scheduledClass.Id, seats = 1 },
            Guid.NewGuid().ToString("N"));

        Assert.AreEqual((HttpStatusCode)StatusCodes.Status429TooManyRequests, limited.StatusCode);
        await TestHttp.AssertProblemAsync(limited, StatusCodes.Status429TooManyRequests);
    }

    [TestMethod]
    public async Task ScheduleEndpoint_SharesLimitWithEnrollmentEndpoints()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        for (var i = 0; i < 30; i++)
        {
            using var response = await TestHttp.PostEnrollmentAsync(
                client,
                new { classId = 1, seats = 0 },
                Guid.NewGuid().ToString("N"));

            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        }

        for (var i = 0; i < 30; i++)
        {
            using var response = await TestHttp.GetScheduleAsync(
                client,
                from: "2030-01-01T00:00:00Z",
                to: "2030-01-02T00:00:00Z",
                roomId: "9999999999");

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }

        using var limited = await TestHttp.GetScheduleAsync(
            client,
            from: "2030-01-01T00:00:00Z",
            to: "2030-01-02T00:00:00Z");

        Assert.AreEqual((HttpStatusCode)StatusCodes.Status429TooManyRequests, limited.StatusCode);
        await TestHttp.AssertProblemAsync(limited, StatusCodes.Status429TooManyRequests);
    }

    [TestMethod]
    public async Task AllEightEndpoints_ShareLimitOf60RequestsPerMinute()
    {
        var user = await TestData.CreateUserAsync(remainingVisits: 5);
        var client = await TestApp.CreateAuthorizedClientAsync(user);

        for (var i = 0; i < 60; i++)
        {
            using var response = await SendIndexedRequestAsync(client, i % 8);

            Assert.AreEqual(ExpectedStatus(i % 8), response.StatusCode);
        }

        using var limited = await TestHttp.GetScheduleAsync(
            client,
            from: "2030-01-01T00:00:00Z",
            to: "2030-01-02T00:00:00Z",
            roomId: "9999999999");

        Assert.AreEqual((HttpStatusCode)StatusCodes.Status429TooManyRequests, limited.StatusCode);
        await TestHttp.AssertProblemAsync(limited, StatusCodes.Status429TooManyRequests);
    }

    private static async Task<HttpResponseMessage> SendIndexedRequestAsync(HttpClient client, int index)
    {
        return index switch
        {
            0 => await TestHttp.PostEnrollmentAsync(
                client,
                new { classId = 1, seats = 0 },
                Guid.NewGuid().ToString("N")),
            1 => await TestHttp.PostSeatsAsync(client, "1", new { seats = 0 }),
            2 => await TestHttp.PostCancelAsync(client, "9999999999"),
            3 => await TestHttp.GetCardAsync(client, "9999999999"),
            4 => await TestHttp.GetScheduleAsync(
                client,
                from: "2030-01-01T00:00:00Z",
                to: "2030-01-02T00:00:00Z",
                roomId: "9999999999"),
            5 => await TestHttp.GetAnalyticsLoadAsync(
                client,
                from: "2030-01-01",
                to: "2030-01-01"),
            6 => await TestHttp.PostWaitlistAsync(
                client,
                new { classId = 1, seats = 0 },
                Guid.NewGuid().ToString("N")),
            _ => await TestHttp.PostWaitlistCancelAsync(client, "9999999999")
        };
    }

    private static HttpStatusCode ExpectedStatus(int index)
    {
        return index switch
        {
            0 => HttpStatusCode.BadRequest,
            1 => HttpStatusCode.BadRequest,
            2 => HttpStatusCode.NotFound,
            3 => HttpStatusCode.NotFound,
            4 => HttpStatusCode.OK,
            5 => HttpStatusCode.Forbidden,
            6 => HttpStatusCode.BadRequest,
            _ => HttpStatusCode.NotFound
        };
    }
}
