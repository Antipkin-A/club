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

    public async Task<EnrollmentCardResponse> ChangeSeatsAsync(
        long userId,
        long enrollmentId,
        int seats,
        CancellationToken ct = default)
    {
        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var peek = await _unitOfWork.Enrollment.GetAsNoTrackingAsync(enrollmentId, ct);

        if (peek is null || peek.UserId != userId)
        {
            throw DomainException.NotFound("Enrollment not found");
        }

        var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(peek.ClassId, ct)
            ?? throw DomainException.NotFound("Class not found");

        var pass = await _unitOfWork.Pass.GetByUserForUpdateAsync(userId, ct)
            ?? throw new InvalidOperationException("Pass not found.");

        var enrollment = await _unitOfWork.Enrollment.GetForUpdateAsync(enrollmentId, ct);

        if (enrollment is null || enrollment.UserId != userId)
        {
            throw DomainException.NotFound("Enrollment not found");
        }

        var now = UtcTime.Now(_timeProvider);

        // решение: порядок проверок — отменённая бронь, отменённое занятие, начало занятия, затем условия изменения.
        if (enrollment.Status == EnrollmentStatuses.Cancelled)
        {
            throw DomainException.Conflict("enrollment-cancelled");
        }

        if (scheduledClass.IsCancelled)
        {
            throw DomainException.Conflict("class-cancelled");
        }

        if (now >= scheduledClass.StartsAt)
        {
            throw DomainException.Conflict("class-started");
        }

        if (seats > enrollment.Seats)
        {
            var delta = seats - enrollment.Seats;

            if (pass.ValidUntil < DateOnly.FromDateTime(now))
            {
                throw DomainException.Conflict("pass-expired");
            }

            var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(enrollment.ClassId, ct);

            if (activeSeats + delta > scheduledClass.Capacity)
            {
                throw DomainException.Conflict("capacity-exceeded");
            }

            if (pass.RemainingVisits < delta)
            {
                throw DomainException.Conflict("pass-exhausted");
            }

            enrollment.Seats = seats;
            pass.RemainingVisits -= delta;

            await _unitOfWork.SaveChangesAsync(ct);
        }
        else if (seats < enrollment.Seats)
        {
            var delta = enrollment.Seats - seats;

            enrollment.Seats = seats;
            pass.RemainingVisits += delta;

            await _unitOfWork.SaveChangesAsync(ct);
        }

        var room = await _unitOfWork.Room.GetByIdAsync(scheduledClass.RoomId, ct)
            ?? throw new InvalidOperationException("Room not found.");

        var response = BuildCard(enrollment, scheduledClass, room, pass);

        await transaction.CommitAsync(ct);

        return response;
    }

    private static EnrollmentCardResponse BuildCard(
        Enrollment enrollment,
        Class scheduledClass,
        Room room,
        Pass pass)
    {
        return new EnrollmentCardResponse
        {
            Id = enrollment.Id,
            Status = enrollment.Status,
            Seats = enrollment.Seats,
            CreatedAt = enrollment.CreatedAt,
            Class = new EnrollmentClassResponse
            {
                Id = scheduledClass.Id,
                Title = scheduledClass.Title,
                StartsAt = scheduledClass.StartsAt,
                DurationMinutes = scheduledClass.DurationMinutes,
                IsCancelled = scheduledClass.IsCancelled,
                Room = new EnrollmentRoomResponse
                {
                    Id = room.Id,
                    Name = room.Name
                }
            },
            Pass = new EnrollmentPassResponse
            {
                RemainingVisits = pass.RemainingVisits,
                ValidUntil = pass.ValidUntil
            }
        };
    }
}
