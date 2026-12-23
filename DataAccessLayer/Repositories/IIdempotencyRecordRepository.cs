using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IIdempotencyRecordRepository : IGenericRepository<IdempotencyRecord>
{
    Task<IdempotencyRecordReservation> ReserveAsync(
        long userId,
        string scope,
        string key,
        string keyHash,
        string requestHash,
        DateTime createdAt,
        CancellationToken ct = default);
}
