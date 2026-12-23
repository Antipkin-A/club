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
        if (request is null)
        {
            throw DomainException.BadRequest("Request body is required.");
        }

        var (classId, seats) = ValidateIdempotentClassRequest(
            idempotencyKey,
            request.ClassId,
            request.Seats);

        var response = await _enrollmentService.CreateAsync(
            CurrentUserId,
            classId,
            seats,
            idempotencyKey!,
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
        var seats = ValidateSeatsRequest(request);

        var response = await _enrollmentService.ChangeSeatsAsync(
            CurrentUserId,
            enrollmentId,
            seats,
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
        if (request is null)
        {
            throw DomainException.BadRequest("Request body is required.");
        }

        var (classId, seats) = ValidateIdempotentClassRequest(
            idempotencyKey,
            request.ClassId,
            request.Seats);

        var response = await _waitlistService.JoinAsync(
            CurrentUserId,
            classId,
            seats,
            idempotencyKey!,
            ct);

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("waitlist/{id}/cancel")]
    [ProducesResponseType(typeof(WaitlistCancelledResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelWaitlist(string id, CancellationToken ct)
    {
        var waitlistEntryId = ParseWaitlistEntryId(id);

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

    private static (long ClassId, int Seats) ValidateIdempotentClassRequest(
        string? idempotencyKey,
        long? classId,
        int? seats)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw DomainException.BadRequest("Idempotency-Key header is required.");
        }

        if (classId is null)
        {
            throw DomainException.BadRequest("classId is required.");
        }

        if (seats is null || seats < 1)
        {
            throw DomainException.BadRequest("seats must be at least 1.");
        }

        return (classId.Value, seats.Value);
    }

    private static int ValidateSeatsRequest(ChangeEnrollmentSeatsRequest? request)
    {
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

        return request.Seats.Value;
    }

    private static long ParseEnrollmentId(string id)
    {
        return ParseId(id, "Invalid enrollment id.");
    }

    private static long ParseWaitlistEntryId(string id)
    {
        return ParseId(id, "Invalid waitlist entry id.");
    }

    private static long ParseId(string id, string errorMessage)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw DomainException.BadRequest(errorMessage);
        }

        return value;
    }
}
