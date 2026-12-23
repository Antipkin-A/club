using System.Data;
using System.Text.Json;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using WebApi.Caching;
using WebApi.Contracts.Enrollments;
using WebApi.Errors;
using WebApi.Idempotency;
using WebApi.Time;

namespace WebApi.Services;

public class EnrollmentService : IEnrollmentService
{
    // решение: ключ идемпотентности действует отдельно для каждой операции (scope).
    private const string CreateScope = "enrollment-create";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IEnrollmentCardCache _enrollmentCardCache;
    private readonly TimeProvider _timeProvider;

    public EnrollmentService(
        IUnitOfWork unitOfWork,
        IIdempotencyService idempotencyService,
        IEnrollmentCardCache enrollmentCardCache,
        TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _idempotencyService = idempotencyService;
        _enrollmentCardCache = enrollmentCardCache;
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
            CreatedAt = now,
            RefundedSeats = 0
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

        await _enrollmentCardCache.InvalidateAsync(new[] { userId }, ct);

        return response;
    }

    public async Task<EnrollmentCardResponse> GetCardAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct = default)
    {
        var lookup = await _enrollmentCardCache.GetAsync(userId, enrollmentId, ct);

        if (lookup.Response is not null)
        {
            return lookup.Response;
        }

        await using var transaction = await _unitOfWork.DbContext.Database
            .BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        var enrollment = await _unitOfWork.Enrollment.GetCardAsync(enrollmentId, ct);

        if (enrollment is null || enrollment.UserId != userId)
        {
            throw DomainException.NotFound("Enrollment not found");
        }

        var pass = await _unitOfWork.Pass.GetByUserAsync(userId, ct)
            ?? throw new InvalidOperationException("Pass not found.");

        var response = BuildCard(enrollment, enrollment.Class, enrollment.Class.Room, pass);

        await transaction.CommitAsync(ct);

        await _enrollmentCardCache.SetAsync(userId, enrollmentId, lookup.Version, response, ct);

        return response;
    }

    public async Task<EnrollmentCardResponse> ChangeSeatsAsync(
        long userId,
        long enrollmentId,
        int seats,
        CancellationToken ct = default)
    {
        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var enrollment = await _unitOfWork.Enrollment.GetForUpdateAsync(enrollmentId, ct);

        if (enrollment is null || enrollment.UserId != userId)
        {
            throw DomainException.NotFound("Enrollment not found");
        }

        var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(enrollment.ClassId, ct)
            ?? throw DomainException.NotFound("Class not found");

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
            var pass = await GetPassForUpdateAsync(userId, ct);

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

            var increasedRoom = await GetRoomAsync(scheduledClass.RoomId, ct);
            var increasedResponse = BuildCard(enrollment, scheduledClass, increasedRoom, pass);

            await transaction.CommitAsync(ct);

            await _enrollmentCardCache.InvalidateAsync(new[] { userId }, ct);

            return increasedResponse;
        }

        if (seats == enrollment.Seats)
        {
            var pass = await GetPassForUpdateAsync(userId, ct);
            var room = await GetRoomAsync(scheduledClass.RoomId, ct);
            var response = BuildCard(enrollment, scheduledClass, room, pass);

            await transaction.CommitAsync(ct);

            return response;
        }

        // решение: уменьшение мест тоже отдаёт освободившиеся места очереди, как и отмена.
        var waitingEntries = await _unitOfWork.Waitlist.GetWaitingForUpdateAsync(enrollment.ClassId, ct);
        var candidates = await SelectWaitlistCandidatesAsync(
            enrollment.ClassId,
            scheduledClass.Capacity,
            enrollment.Seats - seats,
            waitingEntries,
            ct);
        var passes = await LockPassesAsync(new[] { enrollment.UserId }, candidates, ct);

        if (!passes.TryGetValue(enrollment.UserId, out var ownPass))
        {
            throw new InvalidOperationException("Pass not found.");
        }

        var refund = enrollment.Seats - seats;

        enrollment.Seats = seats;
        ownPass.RemainingVisits += refund;

        await _unitOfWork.SaveChangesAsync(ct);

        var convertedUserIds = await ConvertWaitlistAsync(scheduledClass, candidates, passes, now, ct);

        var decreasedRoom = await GetRoomAsync(scheduledClass.RoomId, ct);
        var decreasedResponse = BuildCard(enrollment, scheduledClass, decreasedRoom, ownPass);

        await transaction.CommitAsync(ct);

        await _enrollmentCardCache.InvalidateAsync(
            convertedUserIds.Append(userId),
            ct);

        return decreasedResponse;
    }

    public async Task<CancelEnrollmentResponse> CancelAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct = default)
    {
        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var enrollment = await _unitOfWork.Enrollment.GetForUpdateAsync(enrollmentId, ct);

        if (enrollment is null || enrollment.UserId != userId)
        {
            throw DomainException.NotFound("Enrollment not found");
        }

        var scheduledClass = await _unitOfWork.Class.GetForUpdateAsync(enrollment.ClassId, ct)
            ?? throw DomainException.NotFound("Class not found");

        if (enrollment.Status == EnrollmentStatuses.Cancelled)
        {
            await transaction.CommitAsync(ct);

            return new CancelEnrollmentResponse
            {
                Id = enrollment.Id,
                Status = enrollment.Status,
                RefundedVisits = enrollment.RefundedSeats
            };
        }

        var now = UtcTime.Now(_timeProvider);

        if (!scheduledClass.IsCancelled && now >= scheduledClass.StartsAt)
        {
            throw DomainException.Conflict("class-started");
        }

        // решение: на занятии, отменённом клубом, очередь не раздаётся и остаётся как есть.
        var waitingEntries = scheduledClass.IsCancelled
            ? new List<WaitlistEntry>()
            : await _unitOfWork.Waitlist.GetWaitingForUpdateAsync(enrollment.ClassId, ct);
        var candidates = await SelectWaitlistCandidatesAsync(
            enrollment.ClassId,
            scheduledClass.Capacity,
            enrollment.Seats,
            waitingEntries,
            ct);
        var passes = await LockPassesAsync(new[] { enrollment.UserId }, candidates, ct);

        if (!passes.TryGetValue(enrollment.UserId, out var pass))
        {
            throw new InvalidOperationException("Pass not found.");
        }

        var refund = scheduledClass.IsCancelled
            ? enrollment.Seats
            : scheduledClass.StartsAt - now >= TimeSpan.FromHours(2)
                ? enrollment.Seats
                : 0;

        enrollment.Status = EnrollmentStatuses.Cancelled;
        enrollment.CancelledAt = now;
        enrollment.RefundedSeats = refund;
        pass.RemainingVisits += refund;

        await _unitOfWork.SaveChangesAsync(ct);

        var convertedUserIds = scheduledClass.IsCancelled
            ? new List<long>()
            : await ConvertWaitlistAsync(scheduledClass, candidates, passes, now, ct);

        await transaction.CommitAsync(ct);

        await _enrollmentCardCache.InvalidateAsync(
            convertedUserIds.Append(userId),
            ct);

        return new CancelEnrollmentResponse
        {
            Id = enrollment.Id,
            Status = enrollment.Status,
            RefundedVisits = refund
        };
    }

    private async Task<Pass> GetPassForUpdateAsync(long userId, CancellationToken ct)
    {
        return await _unitOfWork.Pass.GetByUserForUpdateAsync(userId, ct)
            ?? throw new InvalidOperationException("Pass not found.");
    }

    private async Task<Room> GetRoomAsync(long roomId, CancellationToken ct)
    {
        return await _unitOfWork.Room.GetByIdAsync(roomId, ct)
            ?? throw new InvalidOperationException("Room not found.");
    }

    private async Task<List<WaitlistEntry>> SelectWaitlistCandidatesAsync(
        long classId,
        int capacity,
        int freedSeats,
        List<WaitlistEntry> waitingEntries,
        CancellationToken ct)
    {
        if (waitingEntries.Count == 0 || freedSeats <= 0)
        {
            return new List<WaitlistEntry>();
        }

        var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(classId, ct);
        var freeSeatsAfter = capacity - activeSeats + freedSeats;

        if (freeSeatsAfter <= 0)
        {
            return new List<WaitlistEntry>();
        }

        return waitingEntries
            .Where(x => x.Status == WaitlistStatuses.Waiting
                && x.Seats > 0
                && x.Seats <= freeSeatsAfter)
            .ToList();
    }

    private async Task<Dictionary<long, Pass>> LockPassesAsync(
        IEnumerable<long> userIds,
        IEnumerable<WaitlistEntry> candidates,
        CancellationToken ct)
    {
        var ids = userIds
            .Concat(candidates.Select(x => x.UserId))
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        var passes = ids.Count == 0
            ? new List<Pass>()
            : await _unitOfWork.Pass.GetByUsersForUpdateAsync(ids, ct);

        var result = new Dictionary<long, Pass>();

        foreach (var pass in passes)
        {
            result[pass.UserId] = pass;
        }

        return result;
    }

    private async Task<List<long>> ConvertWaitlistAsync(
        Class scheduledClass,
        List<WaitlistEntry> waitingEntries,
        Dictionary<long, Pass> passes,
        DateTime now,
        CancellationToken ct)
    {
        var convertedUserIds = new List<long>();

        if (waitingEntries.Count == 0)
        {
            return convertedUserIds;
        }

        if (scheduledClass.IsCancelled || now >= scheduledClass.StartsAt)
        {
            return convertedUserIds;
        }

        var activeSeats = await _unitOfWork.Enrollment.GetActiveSeatsAsync(scheduledClass.Id, ct);
        var freeSeats = scheduledClass.Capacity - activeSeats;

        if (freeSeats <= 0)
        {
            return convertedUserIds;
        }

        var today = DateOnly.FromDateTime(now);
        var changed = false;

        // решение: неподходящих ожидающих пропускаем, чтобы просроченный абонемент или нехватка мест не блокировали очередь.
        foreach (var entry in waitingEntries.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id))
        {
            if (entry.Status != WaitlistStatuses.Waiting || entry.Seats <= 0 || entry.Seats > freeSeats)
            {
                continue;
            }

            if (!passes.TryGetValue(entry.UserId, out var pass))
            {
                continue;
            }

            if (pass.ValidUntil < today || pass.RemainingVisits < entry.Seats)
            {
                continue;
            }

            await _unitOfWork.Enrollment.CreateAsync(new Enrollment
            {
                UserId = entry.UserId,
                ClassId = scheduledClass.Id,
                Seats = entry.Seats,
                Status = EnrollmentStatuses.Active,
                CreatedAt = now,
                RefundedSeats = 0
            }, ct);

            pass.RemainingVisits -= entry.Seats;
            entry.Status = WaitlistStatuses.Converted;
            freeSeats -= entry.Seats;
            convertedUserIds.Add(entry.UserId);
            changed = true;
        }

        if (changed)
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }

        return convertedUserIds;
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
