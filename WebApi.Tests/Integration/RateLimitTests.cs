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
}
