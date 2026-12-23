using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class IdempotencyRecordRepository : GenericRepository<IdempotencyRecord>, IIdempotencyRecordRepository
{
    private readonly ClubDbContext? _context;

    public IdempotencyRecordRepository(DbSet<IdempotencyRecord> dbSet)
        : base(dbSet)
    {
    }

    public IdempotencyRecordRepository(ClubDbContext context)
        : base(context.Set<IdempotencyRecord>())
    {
        _context = context;
    }

    public async Task<IdempotencyRecordReservation> ReserveAsync(
        long userId,
        string scope,
        string key,
        string keyHash,
        string requestHash,
        DateTime createdAt,
        CancellationToken ct = default)
    {
        var context = _context ?? throw new InvalidOperationException("DbContext is required.");

        var inserted = await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO idempotency_records (user_id, scope, idempotency_key, key_hash, request_hash, status_code, response_json, created_at)
            VALUES ({userId}, {scope}, {key}, {keyHash}, {requestHash}, 0, '', {createdAt})
            ON CONFLICT (user_id, scope, key_hash) DO NOTHING
            """, ct);

        var records = await _dbSet
            .FromSqlInterpolated($"""
                SELECT * FROM idempotency_records
                WHERE user_id = {userId} AND scope = {scope} AND key_hash = {keyHash}
                FOR UPDATE
                """)
            .ToListAsync(ct);

        var record = records.FirstOrDefault()
            ?? throw new InvalidOperationException("Idempotency record not found.");

        return new IdempotencyRecordReservation(record, inserted == 1);
    }
}
