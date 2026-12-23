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
        return await _idempotencyService.ExecuteAsync(
            userId,
            CreateScope,
            idempotencyKey,
            $"{classId}:{seats}",
            async operationCt =>
            {
                var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(classId, operationCt);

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

                if (scheduledClass.HasStarted(now))
                {
                    throw DomainException.Conflict("class-started");
                }

                var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(classId, operationCt);
                var freeSeats = scheduledClass.FreeSeats(activeSeats);

                if (freeSeats >= seats)
                {
                    throw DomainException.Conflict("seats-available");
                }

                var existing = await _unitOfWork.Waitlist.GetWaitingAsync(userId, classId, operationCt);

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
                }, operationCt);

                await _unitOfWork.SaveChangesAsync(operationCt);

                var position = await _unitOfWork.Waitlist.GetWaitingPositionAsync(
                    classId,
                    entry.CreatedAt,
                    entry.Id,
                    operationCt);

                return new WaitlistCreatedResponse
                {
                    Id = entry.Id,
                    ClassId = entry.ClassId,
                    Seats = entry.Seats,
                    Position = position,
                    CreatedAt = entry.CreatedAt
                };
            },
            ct);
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
            || entry.IsConverted)
        {
            throw DomainException.NotFound("Waitlist entry not found");
        }

        if (entry.IsWaiting)
        {
            entry.Cancel(UtcTime.Now(_timeProvider));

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
