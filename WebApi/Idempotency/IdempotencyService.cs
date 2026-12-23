using System.Security.Cryptography;
using System.Text;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using WebApi.Time;

namespace WebApi.Idempotency;

public interface IIdempotencyService
{
    string ComputeKeyHash(string key);

    string ComputeRequestHash(string payload);

    Task<IdempotencyReservation> ReserveAsync(
        long userId,
        string scope,
        string key,
        string keyHash,
        string requestHash,
        CancellationToken ct = default);

    Task CompleteAsync(
        IdempotencyRecord record,
        int statusCode,
        string responseJson,
        CancellationToken ct = default);
}

public class IdempotencyService : IIdempotencyService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public IdempotencyService(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public string ComputeKeyHash(string key)
    {
        return Hash(key);
    }

    public string ComputeRequestHash(string payload)
    {
        return Hash(payload);
    }

    public async Task<IdempotencyReservation> ReserveAsync(
        long userId,
        string scope,
        string key,
        string keyHash,
        string requestHash,
        CancellationToken ct = default)
    {
        var createdAt = UtcTime.Now(_timeProvider);

        var reservation = await _unitOfWork.IdempotencyRecord.ReserveAsync(
            userId,
            scope,
            key,
            keyHash,
            requestHash,
            createdAt,
            ct);

        var record = reservation.Record;

        if (reservation.Inserted)
        {
            return new IdempotencyReservation(IdempotencyReservationStatus.Owned, record, 0, null);
        }

        if (record.RequestHash != requestHash)
        {
            return new IdempotencyReservation(
                IdempotencyReservationStatus.Conflict,
                record,
                record.StatusCode,
                record.ResponseJson);
        }

        return new IdempotencyReservation(
            IdempotencyReservationStatus.Match,
            record,
            record.StatusCode,
            record.ResponseJson);
    }

    public async Task CompleteAsync(
        IdempotencyRecord record,
        int statusCode,
        string responseJson,
        CancellationToken ct = default)
    {
        record.StatusCode = statusCode;
        record.ResponseJson = responseJson;

        await _unitOfWork.SaveChangesAsync(ct);
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }
}
