using System.Text;
using System.Text.Json;

namespace WebApi.Tests.Infrastructure;

public static class TestHttp
{
    public static async Task<HttpResponseMessage> PostEnrollmentAsync(
        HttpClient client,
        object body,
        string? idempotencyKey = null)
    {
        return await PostEnrollmentRawAsync(client, JsonContent(body), idempotencyKey);
    }

    public static async Task<HttpResponseMessage> PostEnrollmentRawAsync(
        HttpClient client,
        HttpContent content,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/enrollments")
        {
            Content = content
        };

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> PostSeatsAsync(
        HttpClient client,
        string enrollmentId,
        object body)
    {
        return await PostSeatsRawAsync(client, enrollmentId, JsonContent(body));
    }

    public static async Task<HttpResponseMessage> PostSeatsRawAsync(
        HttpClient client,
        string enrollmentId,
        HttpContent content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/enrollments/{enrollmentId}/seats")
        {
            Content = content
        };

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> GetCardAsync(
        HttpClient client,
        string enrollmentId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/enrollments/{enrollmentId}");

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> GetAnalyticsLoadAsync(
        HttpClient client,
        string? from = null,
        string? to = null,
        string? roomId = null)
    {
        var parts = new List<string>();

        AddQueryPart(parts, "from", from);
        AddQueryPart(parts, "to", to);
        AddQueryPart(parts, "roomId", roomId);

        var url = parts.Count == 0
            ? "/analytics/load"
            : $"/analytics/load?{string.Join("&", parts)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> GetScheduleAsync(
        HttpClient client,
        string? from = null,
        string? to = null,
        string? roomId = null,
        string? limit = null,
        string? continuationToken = null)
    {
        var parts = new List<string>();

        AddQueryPart(parts, "from", from);
        AddQueryPart(parts, "to", to);
        AddQueryPart(parts, "roomId", roomId);
        AddQueryPart(parts, "limit", limit);
        AddQueryPart(parts, "continuationToken", continuationToken);

        var url = parts.Count == 0
            ? "/schedule"
            : $"/schedule?{string.Join("&", parts)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> PostWaitlistAsync(
        HttpClient client,
        object body,
        string? idempotencyKey = null)
    {
        return await PostWaitlistRawAsync(client, JsonContent(body), idempotencyKey);
    }

    public static async Task<HttpResponseMessage> PostWaitlistRawAsync(
        HttpClient client,
        HttpContent content,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/enrollments/waitlist")
        {
            Content = content
        };

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> PostWaitlistCancelAsync(
        HttpClient client,
        string waitlistEntryId)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/enrollments/waitlist/{waitlistEntryId}/cancel");

        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> PostCancelAsync(
        HttpClient client,
        string enrollmentId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/enrollments/{enrollmentId}/cancel");

        return await client.SendAsync(request);
    }

    private static void AddQueryPart(List<string> parts, string name, string? value)
    {
        if (value is not null)
        {
            parts.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    public static StringContent JsonContent(object? body)
    {
        return new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
    }

    public static StringContent RawJsonContent(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var payload = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(payload);

        return document.RootElement.Clone();
    }

    public static void AssertExactProperties(JsonElement element, params string[] expected)
    {
        Assert.AreEqual(JsonValueKind.Object, element.ValueKind);

        var actual = element
            .EnumerateObject()
            .Select(x => x.Name)
            .OrderBy(x => x)
            .ToArray();

        CollectionAssert.AreEqual(expected.OrderBy(x => x).ToArray(), actual);
    }

    public static async Task<JsonElement> AssertProblemAsync(
        HttpResponseMessage response,
        int status,
        string? reason = null)
    {
        Assert.AreEqual(status, (int)response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var element = await ReadJsonAsync(response);
        AssertProblem(element, status, reason);

        return element;
    }

    public static void AssertProblem(JsonElement element, int status, string? reason = null)
    {
        Assert.AreEqual(status, element.GetProperty("status").GetInt32());
        Assert.IsTrue(element.TryGetProperty("title", out var title));
        Assert.AreEqual(JsonValueKind.String, title.ValueKind);
        Assert.IsFalse(string.IsNullOrWhiteSpace(title.GetString()));

        if (reason is null)
        {
            Assert.IsFalse(element.TryGetProperty("reason", out _));
        }
        else
        {
            Assert.IsTrue(element.TryGetProperty("reason", out var reasonElement));
            Assert.AreEqual(reason, reasonElement.GetString());
        }
    }
}
