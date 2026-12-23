using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.Contracts.Analytics;
using WebApi.Errors;
using WebApi.RateLimiting;
using WebApi.Services;

namespace WebApi.Controllers;

[ApiController]
[Route("analytics")]
[Authorize(Roles = "admin")]
[EnableRateLimiting(RateLimitPolicies.EnrollmentEndpoints)]
public class AnalyticsController : BaseApiController
{
    private const string DateFormat = "yyyy-MM-dd";

    private readonly IAnalyticsService _analyticsService;

    public AnalyticsController(IAnalyticsService analyticsService)
    {
        _analyticsService = analyticsService;
    }

    [HttpGet("load")]
    [ProducesResponseType(typeof(AnalyticsLoadResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLoad(
        [FromQuery(Name = "from")] string? from,
        [FromQuery(Name = "to")] string? to,
        [FromQuery(Name = "roomId")] string? roomId,
        CancellationToken ct)
    {
        if (!TryParseDate(from, out var fromDate))
        {
            throw DomainException.BadRequest("Invalid from.");
        }

        if (!TryParseDate(to, out var toDate))
        {
            throw DomainException.BadRequest("Invalid to.");
        }

        if (toDate < fromDate)
        {
            throw DomainException.BadRequest("to must not be earlier than from.");
        }

        long? parsedRoomId = null;

        if (Request.Query.ContainsKey("roomId"))
        {
            if (!long.TryParse(roomId ?? string.Empty, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                throw DomainException.BadRequest("Invalid roomId.");
            }

            parsedRoomId = value;
        }

        var response = await _analyticsService.GetLoadAsync(fromDate, toDate, parsedRoomId, ct);

        return Ok(response);
    }

    private static bool TryParseDate(string? value, out DateOnly date)
    {
        date = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return DateOnly.TryParseExact(
            value.Trim(),
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }
}
