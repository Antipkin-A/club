using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.Contracts.Schedule;
using WebApi.Errors;
using WebApi.RateLimiting;
using WebApi.Schedule;
using WebApi.Services;
using WebApi.Time;

namespace WebApi.Controllers;

[ApiController]
[Route("schedule")]
[Authorize]
[EnableRateLimiting(RateLimitPolicies.EnrollmentEndpoints)]
public class ScheduleController : BaseApiController
{
    private readonly IScheduleService _scheduleService;

    public ScheduleController(IScheduleService scheduleService)
    {
        _scheduleService = scheduleService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ScheduleResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(
        [FromQuery(Name = "from")] string? from,
        [FromQuery(Name = "to")] string? to,
        [FromQuery(Name = "roomId")] string? roomId,
        [FromQuery(Name = "limit")] string? limit,
        [FromQuery(Name = "continuationToken")] string? continuationToken,
        CancellationToken ct)
    {
        if (!IsoDateTimeParser.TryParseUtc(from, out var fromUtc))
        {
            throw DomainException.BadRequest("Invalid from.");
        }

        if (!IsoDateTimeParser.TryParseUtc(to, out var toUtc))
        {
            throw DomainException.BadRequest("Invalid to.");
        }

        if (toUtc <= fromUtc)
        {
            throw DomainException.BadRequest("to must be later than from.");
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

        var parsedLimit = 20;

        if (Request.Query.ContainsKey("limit")
            && (!int.TryParse(limit ?? string.Empty, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLimit)
                || parsedLimit < 1
                || parsedLimit > 100))
        {
            throw DomainException.BadRequest("limit must be between 1 and 100.");
        }

        ScheduleCursor? cursor = null;

        if (Request.Query.ContainsKey("continuationToken")
            && (!ScheduleCursorCodec.TryDecode(continuationToken ?? string.Empty, out cursor) || cursor is null))
        {
            throw DomainException.BadRequest("Invalid continuationToken.");
        }

        var response = await _scheduleService.GetAsync(
            CurrentUserId,
            fromUtc,
            toUtc,
            parsedRoomId,
            parsedLimit,
            cursor,
            ct);

        return Ok(response);
    }
}
