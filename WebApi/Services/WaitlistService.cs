using System.Text.Json;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using WebApi.Contracts.Waitlist;
using WebApi.Errors;
using WebApi.Idempotency;
using WebApi.Time;

namespace WebApi.Services;

public class WaitlistService : IWaitlistService
{
    // решение: ключ идемпотентности действует отдельно для каждой операции (scope).
    private const string CreateScope = "waitlist-create";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdempotencyService _idempotencyService;
    private readonly TimeProvider _timeProvider;

    public WaitlistService(
        IUnitOfWork unitOfWork,
        IIdempotencyService idempotencyService,
        TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _idempotencyService = idempotencyService;
        _timeProvider = timeProvider;
    }

    public async Task<WaitlistCreatedResponse> JoinAsync(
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
            var stored = JsonSerializer.Deserialize<WaitlistCreatedResponse>(reservation.ResponseJson!, JsonOptions)!;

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

        // решение: порядок проверок — состояние занятия, свободные места, уже существующая запись в очереди.
        if (scheduledClass.IsCancelled)
        {
            throw DomainException.Conflict("class-cancelled");
        }

        if (now >= scheduledClass.StartsAt)
        {
            throw DomainException.Conflict("class-started");
        }

        var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(classId, ct);
        var freeSeats = Math.Max(0, scheduledClass.Capacity - activeSeats);

        if (freeSeats >= seats)
        {
            throw DomainException.Conflict("seats-available");
        }

        var existing = await _unitOfWork.Waitlist.GetWaitingAsync(userId, classId, ct);

        if (existing is not null)
        {
            throw DomainException.Conflict("already-waiting");
        }

        var entry = await _unitOfWork.Waitlist.CreateAsync(new WaitlistEntry
        {
            UserId = userId,
            ClassId = classId,
            Seats = seats,
            Status = WaitlistStatuses.Waiting,
            CreatedAt = now
        }, ct);

        await _unitOfWork.SaveChangesAsync(ct);

        var position = await _unitOfWork.Waitlist.GetWaitingPositionAsync(classId, entry.CreatedAt, entry.Id, ct);

        var response = new WaitlistCreatedResponse
        {
            Id = entry.Id,
            ClassId = entry.ClassId,
            Seats = entry.Seats,
            Position = position,
            CreatedAt = entry.CreatedAt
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

    public async Task<WaitlistCancelledResponse> CancelAsync(
        long userId,
        long waitlistEntryId,
        CancellationToken ct = default)
    {
        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var entry = await _unitOfWork.Waitlist.GetForUpdateAsync(waitlistEntryId, ct);

        // решение: запись в статусе converted уже не находится в очереди, поэтому для неё 404.
        if (entry is null
            || entry.UserId != userId
            || entry.Status == WaitlistStatuses.Converted)
        {
            throw DomainException.NotFound("Waitlist entry not found");
        }

        if (entry.Status == WaitlistStatuses.Waiting)
        {
            entry.Status = WaitlistStatuses.Cancelled;
            entry.CancelledAt = UtcTime.Now(_timeProvider);

            await _unitOfWork.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);

        return new WaitlistCancelledResponse
        {
            Id = entry.Id,
            Status = entry.Status
        };
    }
}
