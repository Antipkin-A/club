using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using WebApi.Errors;
using WebApi.Time;

namespace WebApi.Idempotency;

public interface IIdempotencyService
{
    string ComputeKeyHash(string key);

    string ComputeRequestHash(string payload);

    Task<TResponse> ExecuteAsync<TResponse>(
        long userId,
        string scope,
        string key,
        string requestPayload,
        Func<CancellationToken, Task<TResponse>> operation,
        CancellationToken ct = default);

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
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public IdempotencyService(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<TResponse> ExecuteAsync<TResponse>(
        long userId,
        string scope,
        string key,
        string requestPayload,
        Func<CancellationToken, Task<TResponse>> operation,
        CancellationToken ct = default)
    {
        var keyHash = ComputeKeyHash(key);
        var requestHash = ComputeRequestHash(requestPayload);

        await using var transaction = await _unitOfWork.DbContext.Database.BeginTransactionAsync(ct);

        var reservation = await ReserveAsync(userId, scope, key, keyHash, requestHash, ct);

        if (reservation.Status == IdempotencyReservationStatus.Match)
        {
            var stored = JsonSerializer.Deserialize<TResponse>(reservation.ResponseJson!, JsonOptions)!;

            await transaction.CommitAsync(ct);

            return stored;
        }

        if (reservation.Status == IdempotencyReservationStatus.Conflict)
        {
            // решение: повтор ключа с другим телом отклоняется с собственным reason, контракт этот случай не задаёт.
            throw DomainException.Conflict("idempotency-key-conflict");
        }

        var response = await operation(ct);
        var responseJson = JsonSerializer.Serialize(response, JsonOptions);

        await CompleteAsync(reservation.Record, StatusCodes.Status201Created, responseJson, ct);
        await transaction.CommitAsync(ct);

        return response;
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
