using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class WaitlistRepository : GenericRepository<WaitlistEntry>, IWaitlistRepository
{
    public WaitlistRepository(DbSet<WaitlistEntry> dbSet)
        : base(dbSet)
    {
    }

    public async Task<List<WaitlistEntry>> GetWaitingForUpdateAsync(long classId, CancellationToken ct = default)
    {
        return await _dbSet
            .FromSqlInterpolated($"""
                SELECT * FROM waitlist_entries
                WHERE class_id = {classId} AND status = {WaitlistStatuses.Waiting}
                ORDER BY created_at, id
                FOR UPDATE
                """)
            .ToListAsync(ct);
    }

    public async Task<WaitlistEntry?> GetWaitingAsync(
        long userId,
        long classId,
        CancellationToken ct = default)
    {
        return await _dbSet.FirstOrDefaultAsync(
            x => x.UserId == userId
                && x.ClassId == classId
                && x.Status == WaitlistStatuses.Waiting,
            ct);
    }

    public async Task<int> GetWaitingPositionAsync(
        long classId,
        DateTime createdAt,
        long entryId,
        CancellationToken ct = default)
    {
        // решение: при равном времени постановки порядок и позиция определяются id записи.
        var earlier = await _dbSet.CountAsync(
            x => x.ClassId == classId
                && x.Status == WaitlistStatuses.Waiting
                && (x.CreatedAt < createdAt || (x.CreatedAt == createdAt && x.Id < entryId)),
            ct);

        return earlier + 1;
    }

    public async Task<WaitlistEntry?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var entries = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM waitlist_entries WHERE id = {id} FOR UPDATE")
            .ToListAsync(ct);

        return entries.FirstOrDefault();
    }
}
