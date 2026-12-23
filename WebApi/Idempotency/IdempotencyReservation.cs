using DataAccessLayer.Entities;

namespace WebApi.Idempotency;

public enum IdempotencyReservationStatus
{
    Owned,
    Match,
    Conflict
}

public sealed record IdempotencyReservation(
    IdempotencyReservationStatus Status,
    IdempotencyRecord Record,
    int StatusCode,
    string? ResponseJson);
