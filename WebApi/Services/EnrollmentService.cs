using System.Text.Json;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using WebApi.Contracts.Enrollments;
using WebApi.Errors;
using WebApi.Idempotency;
using WebApi.Time;

namespace WebApi.Services;

public class EnrollmentService : IEnrollmentService
{
    private const string CreateScope = "enrollment-create";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdempotencyService _idempotencyService;
    private readonly TimeProvider _timeProvider;

    public EnrollmentService(
        IUnitOfWork unitOfWork,
        IIdempotencyService idempotencyService,
        TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _idempotencyService = idempotencyService;
        _timeProvider = timeProvider;
    }

    public async Task<EnrollmentCreatedResponse> CreateAsync(
        long userId,
        long classId,
        int seats,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var keyHash = _idempotencyService.ComputeKeyHash(idempotencyKey);
        var requestHash = _idempotencyService.ComputeRequestHash($"{classId}:{seats}");

        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var reservation = await _idempotencyService.ReserveAsync(
            userId,
            CreateScope,
            idempotencyKey,
            keyHash,
            requestHash,
            ct);

        if (reservation.Status == IdempotencyReservationStatus.Match)
        {
            var stored = JsonSerializer.Deserialize<EnrollmentCreatedResponse>(reservation.ResponseJson!, JsonOptions)!;

            await transaction.CommitAsync(ct);

            return stored;
        }

        if (reservation.Status == IdempotencyReservationStatus.Conflict)
        {
            // решение: повтор ключа с другим телом отклоняется с собственным reason, контракт этот случай не задаёт.
            throw DomainException.Conflict("idempotency-key-conflict");
        }

        var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(classId, ct);

        if (scheduledClass is null)
        {
            throw DomainException.NotFound("Class not found");
        }

        var now = UtcTime.Now(_timeProvider);

        // решение: порядок проверок — состояние занятия, срок абонемента, места, остаток посещений.
        if (scheduledClass.IsCancelled)
        {
            throw DomainException.Conflict("class-cancelled");
        }

        if (now >= scheduledClass.StartsAt)
        {
            throw DomainException.Conflict("class-started");
        }

        var pass = await _unitOfWork.Pass.GetByUserForUpdateAsync(userId, ct);

        if (pass is null)
        {
            throw new InvalidOperationException("Pass not found.");
        }

        if (pass.ValidUntil < DateOnly.FromDateTime(now))
        {
            throw DomainException.Conflict("pass-expired");
        }

        var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(classId, ct);

        if (activeSeats + seats > scheduledClass.Capacity)
        {
            throw DomainException.Conflict("capacity-exceeded");
        }

        if (pass.RemainingVisits < seats)
        {
            throw DomainException.Conflict("pass-exhausted");
        }

        var enrollment = await _unitOfWork.Enrollment.CreateAsync(new Enrollment
        {
            UserId = userId,
            ClassId = classId,
            Seats = seats,
            Status = EnrollmentStatuses.Active,
            CreatedAt = now
        }, ct);

        pass.RemainingVisits -= seats;

        await _unitOfWork.SaveChangesAsync(ct);

        var response = new EnrollmentCreatedResponse
        {
            Id = enrollment.Id,
            ClassId = enrollment.ClassId,
            Seats = enrollment.Seats,
            Status = enrollment.Status,
            CreatedAt = enrollment.CreatedAt
        };

        var responseJson = JsonSerializer.Serialize(response, JsonOptions);

        await _idempotencyService.CompleteAsync(
            reservation.Record,
            StatusCodes.Status201Created,
            responseJson,
            ct);

        await transaction.CommitAsync(ct);

        return response;
    }
}
