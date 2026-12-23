using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.Contracts.Enrollments;
using WebApi.Contracts.Waitlist;
using WebApi.Errors;
using WebApi.RateLimiting;
using WebApi.Services;

namespace WebApi.Controllers;

[ApiController]
[Route("enrollments")]
[Authorize]
[EnableRateLimiting(RateLimitPolicies.EnrollmentEndpoints)]
public class EnrollmentsController : BaseApiController
{
    private readonly IEnrollmentService _enrollmentService;
    private readonly IWaitlistService _waitlistService;

    public EnrollmentsController(
        IEnrollmentService enrollmentService,
        IWaitlistService waitlistService)
    {
        _enrollmentService = enrollmentService;
        _waitlistService = waitlistService;
    }

    [HttpPost]
    [ProducesResponseType(typeof(EnrollmentCreatedResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] CreateEnrollmentRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw DomainException.BadRequest("Idempotency-Key header is required.");
        }

        if (request is null)
        {
            throw DomainException.BadRequest("Request body is required.");
        }

        if (request.ClassId is null)
        {
            throw DomainException.BadRequest("classId is required.");
        }

        if (request.Seats is null || request.Seats < 1)
        {
            throw DomainException.BadRequest("seats must be at least 1.");
        }

        var response = await _enrollmentService.CreateAsync(
            CurrentUserId,
            request.ClassId.Value,
            request.Seats.Value,
            idempotencyKey,
            ct);

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("{id}/seats")]
    [ProducesResponseType(typeof(EnrollmentCardResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeSeats(
        string id,
        [FromBody] ChangeEnrollmentSeatsRequest? request,
        CancellationToken ct)
    {
        var enrollmentId = ParseEnrollmentId(id);

        if (request is null)
        {
            throw DomainException.BadRequest("Request body is required.");
        }

        if (request.Seats is null)
        {
            throw DomainException.BadRequest("seats is required.");
        }

        if (request.Seats < 1)
        {
            throw DomainException.BadRequest("seats must be at least 1.");
        }

        var response = await _enrollmentService.ChangeSeatsAsync(
            CurrentUserId,
            enrollmentId,
            request.Seats.Value,
            ct);

        return Ok(response);
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(EnrollmentCardResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCard(string id, CancellationToken ct)
    {
        var enrollmentId = ParseEnrollmentId(id);

        var response = await _enrollmentService.GetCardAsync(CurrentUserId, enrollmentId, ct);

        return Ok(response);
    }

    [HttpPost("waitlist")]
    [ProducesResponseType(typeof(WaitlistCreatedResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> JoinWaitlist(
        [FromBody] CreateWaitlistRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw DomainException.BadRequest("Idempotency-Key header is required.");
        }

        if (request is null)
        {
            throw DomainException.BadRequest("Request body is required.");
        }

        if (request.ClassId is null)
        {
            throw DomainException.BadRequest("classId is required.");
        }

        if (request.Seats is null || request.Seats < 1)
        {
            throw DomainException.BadRequest("seats must be at least 1.");
        }

        var response = await _waitlistService.JoinAsync(
            CurrentUserId,
            request.ClassId.Value,
            request.Seats.Value,
            idempotencyKey,
            ct);

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("waitlist/{id}/cancel")]
    [ProducesResponseType(typeof(WaitlistCancelledResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelWaitlist(string id, CancellationToken ct)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var waitlistEntryId))
        {
            throw DomainException.BadRequest("Invalid waitlist entry id.");
        }

        var response = await _waitlistService.CancelAsync(CurrentUserId, waitlistEntryId, ct);

        return Ok(response);
    }

    [HttpPost("{id}/cancel")]
    [ProducesResponseType(typeof(CancelEnrollmentResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(string id, CancellationToken ct)
    {
        var enrollmentId = ParseEnrollmentId(id);

        var response = await _enrollmentService.CancelAsync(CurrentUserId, enrollmentId, ct);

        return Ok(response);
    }

    private static long ParseEnrollmentId(string id)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var enrollmentId))
        {
            throw DomainException.BadRequest("Invalid enrollment id.");
        }

        return enrollmentId;
    }
}
